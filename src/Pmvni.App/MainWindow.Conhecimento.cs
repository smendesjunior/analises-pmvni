using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    CancellationTokenSource? leituraDoHistorico;

    static TextBlock NotaDaCentral(string texto, bool titulo = false)
    {
        var bloco = new TextBlock { Text = texto, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        if (titulo) bloco.FontWeight = Tipografia.PesoForte;
        return bloco;
    }

    static ContentDialog DialogoDaCentral(string titulo, StackPanel corpo, string acao, string fechar)
    {
        var d = new ContentDialog
        {
            Title = titulo, PrimaryButtonText = acao, CloseButtonText = fechar, DefaultButton = ContentDialogButton.None,
            Content = new ScrollViewer { Content = corpo, MaxHeight = 560, HorizontalScrollMode = ScrollMode.Disabled }
        };
        d.Resources["ContentDialogMaxWidth"] = 620.0;
        return d;
    }

    static ComboBox EscolhaDaCentral(string rotulo) => new()
    {
        Header = rotulo, PlaceholderText = "Selecione", HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };

    Task EnsinarPeloItemAsync()
    {
        if (sessao?.Atual is null || ItemSelecionado is not { } item) return Task.CompletedTask;
        var tema = VereditoDoAnalista.IdNormalizado(VereditoDoAnalista.IdDaIa(item));
        return ProporOrientacaoAsync(tema, item.Criado ? "omissao" : !item.Incluido ? "exigencia" : null);
    }

    // Usa apenas o código institucional. A justificativa e os textos do caso nunca preenchem a proposta.
    (ContentDialog Dialogo, ComboBox Tema, ComboBox Motivo, TextBox Texto) FormularioDeOrientacao(
        string? tema, string? motivo, string? sugestao, IReadOnlyList<string> termos)
    {
        var painel = new StackPanel { Spacing = 12 };
        painel.Children.Add(NotaDaCentral("Ensine como conferir em projetos futuros. A proposta ficará pendente até você aprová-la na Central de conhecimento."));
        var temas = EscolhaDaCentral("Grupo e assunto");
        foreach (var t in TemasDaAnalise.Todos)
        {
            var item = new ComboBoxItem { Content = t.ToString(), Tag = t.Id };
            temas.Items.Add(item);
            if (tema == t.Id) temas.SelectedItem = item;
        }
        painel.Children.Add(temas);
        var motivos = EscolhaDaCentral("O que motivou a revisão?");
        foreach (var (chave, nome) in CentralDeConhecimento.Motivos)
        {
            var item = new ComboBoxItem { Content = nome, Tag = chave };
            motivos.Items.Add(item);
            if (motivo == chave) motivos.SelectedItem = item;
        }
        painel.Children.Add(motivos);
        var caixa = new TextBox
        {
            Header = "Como a IA deve conferir?", Text = sugestao ?? "", MaxLength = CentralDeConhecimento.Limite,
            PlaceholderText = "Exemplo — Somar as cotas parciais entre as mesmas faces antes de comparar com a cota total.",
            TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, MinHeight = 106
        };
        painel.Children.Add(caixa);
        var aviso = NotaDaCentral("");
        painel.Children.Add(aviso);
        painel.Children.Add(NotaDaCentral("Use uma frase geral. Omita nomes, endereços, identificadores, links, limites específicos do projeto e decisões automáticas."));
        var d = DialogoDaCentral("Ensinar à IA", painel, "Guardar proposta", "Cancelar");
        d.DefaultButton = ContentDialogButton.Primary;
        void Validar()
        {
            var erro = CentralDeConhecimento.Validar((temas.SelectedItem as ComboBoxItem)?.Tag as string,
                (motivos.SelectedItem as ComboBoxItem)?.Tag as string, caixa.Text, termos);
            d.IsPrimaryButtonEnabled = erro is null;
            aviso.Text = $"{caixa.Text.Length}/{CentralDeConhecimento.Limite}  ·  " + (erro ?? "Pronta para revisão");
        }
        caixa.RegisterPropertyChangedCallback(TextBox.TextProperty, (_, _) => Validar());
        d.Opened += (_, _) => Validar();
        temas.SelectionChanged += (_, _) => Validar();
        motivos.SelectionChanged += (_, _) => Validar();
        Validar();
        return (d, temas, motivos, caixa);
    }

    async Task ProporOrientacaoAsync(string? tema, string? motivo = null, string? sugestao = null)
    {
        var termos = sessao is { } atual ? DadosSensiveis.IncluirCapaAtual(atual.Revisao.Projeto,
            DadosSensiveis.TermosDoProcesso(atual.Conteudo.Recebido)) : [];
        var (d, assuntos, motivos, caixa) = FormularioDeOrientacao(tema, motivo, sugestao, termos);
        if (await filaDialogos.MostrarAsync(d, Glifos.Livro) != ContentDialogResult.Primary ||
            assuntos.SelectedItem is not ComboBoxItem { Tag: string assunto } ||
            motivos.SelectedItem is not ComboBoxItem { Tag: string tipo }) return;
        var texto = caixa.Text;
        var raiz = PastaDados.Raiz;
        try
        {
            await Task.Run(() => CentralDeConhecimento.Propor(raiz, assunto, tipo, texto, DateTimeOffset.UtcNow, termos));
            MostrarMensagem(InfoBarSeverity.Success, "Proposta pendente",
                "Revise em Ajustes › Inteligência artificial › Central de conhecimento. A análise atual permanece como está.");
        }
        catch (InvalidOperationException e) { MostrarMensagem(InfoBarSeverity.Warning, "Proposta não guardada", e.Message); }
        await MostrarAprendizadoAsync();
    }

    static (ContentDialog Dialogo, ComboBox Lista) DialogoDeOrientacoes(IReadOnlyList<OrientacaoDoAnalista> orientacoes, bool usar)
    {
        var corpo = new StackPanel { Spacing = 12 };
        var lista = EscolhaDaCentral("Assunto, versão e situação");
        var temas = TemasDaAnalise.Todos.ToDictionary(t => t.Id);
        foreach (var o in orientacoes.OrderBy(o => o.Pendente ? 0 : o.Ativa ? 1 : 2).ThenByDescending(o => o.CriadaEm))
            lista.Items.Add(new ComboBoxItem { Tag = o.Id, Content = $"{temas[o.Tema]} · v{o.Versao} · {o.Estado}" });
        corpo.Children.Add(lista);
        var metadados = NotaDaCentral("");
        var texto = NotaDaCentral("", true);
        var anterior = NotaDaCentral("");
        var aviso = NotaDaCentral("");
        corpo.Children.Add(metadados);
        corpo.Children.Add(texto);
        corpo.Children.Add(anterior);
        corpo.Children.Add(aviso);
        if (!usar) corpo.Children.Add(NotaDaCentral("O envio está desligado. Mesmo após a aprovação, a IA só receberá orientações se você ligar o uso de lições."));
        var d = DialogoDaCentral("Central de conhecimento", corpo, "", "Fechar");
        lista.SelectionChanged += (_, _) =>
        {
            if (lista.SelectedItem is not ComboBoxItem { Tag: string chave }) return;
            var o = orientacoes.Single(x => x.Id == chave);
            var grupo = temas[o.Tema].Grupo;
            var outras = orientacoes.Count(x => x.Ativa && x.Tema != o.Tema && temas[x.Tema].Grupo == grupo);
            var vigente = orientacoes.FirstOrDefault(x => x.Ativa && x.Tema == o.Tema && x.Id != o.Id);
            var pendente = orientacoes.Any(x => x.Pendente && x.Tema == o.Tema);
            metadados.Text = $"{CentralDeConhecimento.Motivos[o.Motivo]} · criada em {o.CriadaEm.ToLocalTime():dd/MM/yyyy HH:mm}"
                + (o.DecididaEm is { } data ? $" · decisão em {data.ToLocalTime():dd/MM/yyyy HH:mm}" : "");
            texto.Text = o.Texto;
            anterior.Visibility = vigente is null ? Visibility.Collapsed : Visibility.Visible;
            anterior.Text = vigente is null ? "" : $"Em vigor · versão {vigente.Versao}\n{vigente.Texto}";
            d.PrimaryButtonText = o.Pendente ? "Aprovar" : pendente ? "" : "Nova versão";
            d.SecondaryButtonText = o.Pendente ? "Recusar" : o.Ativa ? "Suspender" : "";
            d.IsPrimaryButtonEnabled = !o.Pendente || outras < CentralDeConhecimento.PorGrupo;
            aviso.Text = o.Pendente
                ? outras >= CentralDeConhecimento.PorGrupo ? $"O grupo {grupo} já tem duas orientações em uso. Suspenda uma para abrir espaço."
                : (vigente is null ? "" : "A aprovação substituirá a versão em vigor. ") +
                    "Confira se o texto vale para outros projetos e está livre de dados pessoais. A orientação não altera as regras legais."
                : o.Ativa ? "Suspender interrompe o uso nas próximas análises. A versão fica no histórico."
                : "Versão arquivada. As análises não recebem este texto.";
        };
        lista.SelectedIndex = 0;
        return (d, lista);
    }

    async Task RevisarOrientacoesAsync()
    {
        var raiz = PastaDados.Raiz;
        var orientacoes = await Task.Run(() => CentralDeConhecimento.Ler(raiz));
        if (orientacoes.Count == 0) { await MostrarAprendizadoAsync(); return; }
        var (d, lista) = DialogoDeOrientacoes(orientacoes, ArmazemDeVereditos.UsarLicoes(raiz));
        var acao = await filaDialogos.MostrarAsync(d, Glifos.Livro);
        if (acao == ContentDialogResult.None || lista.SelectedItem is not ComboBoxItem { Tag: string id }) return;
        var o = orientacoes.Single(x => x.Id == id);
        if (!o.Pendente && acao == ContentDialogResult.Primary)
        {
            await ProporOrientacaoAsync(o.Tema, o.Motivo, o.Texto);
            return;
        }
        if (acao == ContentDialogResult.Secondary && !await Perguntas.Atual.ConfirmarAsync(
            o.Ativa ? "Suspender esta orientação?" : "Recusar esta proposta?", o.Texto, o.Ativa ? "Suspender" : "Recusar", "Cancelar")) return;
        try
        {
            await Task.Run(() => CentralDeConhecimento.Decidir(raiz, o, acao == ContentDialogResult.Primary, DateTimeOffset.UtcNow));
            MostrarMensagem(InfoBarSeverity.Success, acao == ContentDialogResult.Primary ? "Orientação aprovada" :
                o.Ativa ? "Orientação suspensa" : "Proposta recusada", "O histórico foi atualizado. A decisão vale para as próximas análises.");
        }
        catch (InvalidOperationException e) { MostrarMensagem(InfoBarSeverity.Warning, "Decisão não registrada", e.Message); }
        await MostrarAprendizadoAsync();
    }
}
