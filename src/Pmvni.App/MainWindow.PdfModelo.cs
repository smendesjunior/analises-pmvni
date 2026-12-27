using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task ConfigurarModeloPdfAsync(string comando)
    {
        // Também é possível escolher o modelo antes de abrir o primeiro arquivo.
        if (!PodeConsultarPdf(local: true)) return;
        var sessao = historicoPdf;
        var conversa = sessao.Conversa;
        var atual = ModeloPrancha.Ler(ajustes.ModeloPdf);
        bool Valido() => !fechada && moduloAtual == Modulo.Pdf && !abrindoPdf && aberturaReferenciaPdf is null &&
            consultaPdf is null && sessao == historicoPdf && sessao.Conversa == conversa && ajustes.ModeloPdf == atual.Chave;

        var pecas = await LerPecasAsync();
        if (!Valido()) return;
        var catalogo = CatalogoPrancha();
        var opcoes = ModeloDaPerguntaPdf.Opcoes(comando, atual, catalogo);
        if (opcoes.Length == 0)
        {
            StatusPdf.Text = $"Nenhum modelo de {comando} no catálogo. Atualize a lista em Ajustes.";
            return;
        }
        var programa = opcoes[0].Fonte switch
        {
            Provedor.ChatGpt => pecas.Codex,
            Provedor.Claude => pecas.Claude,
            _ => pecas.Antigravity
        };
        var instalado = !string.IsNullOrEmpty(programa);
        var (dialogo, escolha) = SeletorModeloPdf(comando, atual, catalogo, opcoes, instalado);
        if (await filaDialogos.MostrarAsync(dialogo, Glifos.Ia) != ContentDialogResult.Primary ||
            !Valido() || escolha() is not { } escolhido || !opcoes.Contains(escolhido)) return;
        AplicarModeloPdf(escolhido, instalado);
    }

    static (ContentDialog Dialogo, Func<ModeloPrancha?> Escolha) SeletorModeloPdf(string comando, ModeloPrancha atual,
        IReadOnlyList<ModeloPrancha> catalogo, ModeloPrancha[] opcoes, bool instalado)
    {
        var fonte = opcoes[0].Fonte;
        var soNivel = comando == "Esforço";
        var bloco = new StackPanel { Spacing = 10 };
        bloco.Children.Add(CartoesDePainel.Campo("Em uso no PDF", TextoDaPrancha(ModeloDaPerguntaPdf.Nome(atual))));
        var modelos = new ComboBox { Header = "Modelo", HorizontalAlignment = HorizontalAlignment.Stretch };
        var niveis = new ComboBox { Header = "Esforço", HorizontalAlignment = HorizontalAlignment.Stretch };
        if (!soNivel) bloco.Children.Add(modelos);
        bloco.Children.Add(niveis);
        var aviso = CartoesDePainel.Apoio("");
        bloco.Children.Add(aviso);
        var app = fonte switch
        {
            Provedor.ChatGpt => "Codex",
            Provedor.Claude => "Claude Code",
            _ => "Antigravity"
        };
        bloco.Children.Add(CartoesDePainel.Apoio(instalado
            ? $"As próximas perguntas do PDF usarão a conta do {app}."
            : $"{app} não encontrado. Você pode salvar a preferência, mas precisa instalar o aplicativo e entrar na conta para consultar."));
        var dialogo = new ContentDialog
        {
            Title = soNivel ? "Esforço no PDF" : comando + " no PDF", Content = bloco,
            PrimaryButtonText = "Aplicar ao PDF", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = false
        };
        ModeloPrancha? Escolha() => ModeloPrancha.TentarLer((niveis.SelectedItem as ComboBoxItem)?.Tag as string);
        void AtualizarEscolha()
        {
            var escolha = Escolha();
            dialogo.IsPrimaryButtonEnabled = escolha is not null && escolha != atual;
            aviso.Text = escolha is not null && !catalogo.Contains(escolha)
                ? "A escolha atual está fora do catálogo local. Atualize a lista em Ajustes para conferir os níveis disponíveis."
                : niveis.Items.Count == 1 ? "O catálogo oferece somente este nível para o modelo." : "";
            aviso.Visibility = aviso.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        niveis.SelectionChanged += (_, _) => AtualizarEscolha();
        void MontarNiveis(string id)
        {
            niveis.Items.Clear();
            var lista = opcoes.Where(m => m.Id == id).ToArray();
            foreach (var opcao in lista)
                niveis.Items.Add(new ComboBoxItem { Content = ModeloDaPerguntaPdf.Nivel(opcao), Tag = opcao.Chave });
            niveis.IsEnabled = lista.Length > 1;
            niveis.SelectedIndex = Math.Max(0, Array.IndexOf(lista, atual));
            AtualizarEscolha();
        }
        if (soNivel) MontarNiveis(atual.Id);
        else
        {
            var ids = opcoes.Select(m => m.Id).Distinct().ToArray();
            foreach (var id in ids) modelos.Items.Add(id);
            modelos.SelectedIndex = fonte == atual.Fonte ? Array.IndexOf(ids, atual.Id) : 0;
            MontarNiveis(ids[modelos.SelectedIndex]);
            modelos.SelectionChanged += (_, _) =>
            {
                if (modelos.SelectedItem is string id) MontarNiveis(id);
            };
        }
        return (dialogo, Escolha);
    }

    void AplicarModeloPdf(ModeloPrancha modelo, bool instalado)
    {
        var anterior = ajustes.ModeloPdf;
        ajustes.ModeloPdf = modelo.Chave;
        if (!Autoteste.Ativo && !SalvarAjustes())
        {
            ajustes.ModeloPdf = anterior;
            StatusPdf.Text = "Não foi possível salvar a preferência. O modelo anterior continua em uso.";
            return;
        }
        var repetido = compararModeloPdf == modelo.Chave;
        AtualizarModeloPdf();
        StatusPdf.Text = "Modelo do PDF atualizado." +
            (repetido ? " Comparação removida porque os modelos são iguais." : "") +
            (instalado ? "" : " Instale o aplicativo e entre na conta antes de perguntar.");
    }

    Task MostrarConsultasPdfAsync(string comando)
    {
        var arquivos = comando == "Arquivos consultados";
        return MostrarDialogoAsync(comando, new ScrollViewer { MaxHeight = 420, Content = PainelDeConsultasPdf(arquivos) },
            arquivos ? Glifos.Documento : Glifos.Grafico);
    }

    StackPanel PainelDeConsultasPdf(bool arquivos)
    {
        var painel = new StackPanel { Spacing = 10 };
        var consultas = historicoPdf.Turnos.Where(t => t.Consulta && t.Conversa == historicoPdf.Conversa).Reverse().ToList();
        if (consultas.Count == 0)
            painel.Children.Add(TextoDaPrancha("Ainda não há respostas nesta conversa."));
        else
            painel.Children.Add(CartoesDePainel.Apoio(arquivos ? "Documentos das consultas desta conversa." :
                "Consultas desta conversa. O tempo total inclui o preparo das evidências. O saldo da conta não está disponível."));
        foreach (var t in consultas)
        {
            painel.Children.Add(CartoesDePainel.Cartao(t.Data.ToString("dd/MM/yyyy HH:mm:ss"),
                arquivos ? Glifos.Documento : Glifos.Grafico, out var corpo));
            corpo.Children.Add(CartoesDePainel.Valor(t.Pergunta, forte: true));
            if (arquivos)
            {
                var nomes = t.Arquivos.Length > 0 ? t.Arquivos : ArquivosDasRegioesPdf(t.Regioes, "PDF principal");
                corpo.Children.Add(TextoDaPrancha(nomes.Length > 0 ? string.Join("\n", nomes) : "Arquivos não registrados."));
                foreach (var fonte in t.Fontes)
                    corpo.Children.Add(CartoesDePainel.Apoio($"{fonte.Titulo} · pág. {fonte.Pagina}"));
            }
            else if (t.Uso is { Principal: not null } uso)
            {
                corpo.Children.Add(CartoesDePainel.Apoio("Total · " + uso.Resumo()));
                corpo.Children.Add(TextoDaPrancha(uso.Principal.Detalhe()));
                if (uso.Segunda is { } segunda) corpo.Children.Add(TextoDaPrancha(segunda.Detalhe()));
            }
            else
            {
                // Os históricos antigos trazem o tempo somente no texto do resumo.
                corpo.Children.Add(TextoDaPrancha(t.Modelo));
                corpo.Children.Add(CartoesDePainel.Apoio("Consumo de tokens indisponível neste registro."));
            }
        }
        return painel;
    }
}
