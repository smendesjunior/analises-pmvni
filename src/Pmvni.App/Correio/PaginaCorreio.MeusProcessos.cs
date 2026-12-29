using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    sealed record OpcaoAnalista(Etiqueta Etiqueta, string Conta, bool Homonima)
    {
        public string Nome => Homonima ? $"{Etiqueta.Nome} · {Etiqueta.Chave}" : Etiqueta.Nome;
        public string Rotulo => Etiqueta.Rotulo(Homonima);
        public string Tipo => Etiqueta.Tipo == TipoEtiqueta.Responsavel ? "Responsável" : "Categoria";
        public EtiquetaAnalista Codigo { get; } = new(Etiqueta.ContaId, Etiqueta.Chave);
        public override string ToString() => $"{Nome} · {Tipo} · {Conta}";
    }

    internal Task AbrirVistaAsync(VistaSalva vista)
    {
        navegacao.Alcance = AlcancePesquisa.Todas;
        var nova = new AbaEmail(TipoAbaEmail.Pesquisa, vista.Nome, ContaId, navegacao.Pasta,
            Termo: vista.Consulta, Alcance: AlcancePesquisa.Todas) { MeusProcessos = vista.PorAnalista };
        return PesquisarNaAbaAsync(navegacao.Abrir(nova));
    }

    MenuFlyoutItem MenuEscolherAnalista()
    {
        var item = Item("Escolher analista…", Glifos.Pessoas, ConfigurarAnalistaAsync);
        AutomationProperties.SetAutomationId(item, "EmailMenuAnalista");
        return item;
    }

    CoresEmail.AnalistaVisivel? DescreverAnalista(Preferencias opcoes)
    {
        if (pesquisa?.Analistas is not { } filtros) return null;
        if (filtros.Length == 0)
            return new("Escolher analista", "Todos os processos · Escolher etiquetas por conta");
        var nomes = new List<string>();
        var detalhes = new List<string>();
        foreach (var grupo in filtros.GroupBy(f => f.ContaId))
        {
            var conta = opcoes.Contas.FirstOrDefault(c => c.Id == grupo.Key);
            var catalogo = opcoes.Catalogo(grupo.Key, resumos, ChavesDaEntrada(grupo.Key)).ToArray();
            var comparador = opcoes.ComparadorEtiquetas(grupo.Key);
            foreach (var item in grupo)
            {
                var marca = catalogo.FirstOrDefault(e => comparador.Equals(e.Chave, item.Chave));
                bool homonima = marca != null && catalogo.Any(e => !comparador.Equals(e.Chave, item.Chave) &&
                        e.Nome.Equals(marca.Nome, StringComparison.CurrentCultureIgnoreCase));
                var rotulo = marca?.Rotulo(homonima) ?? (Etiqueta.ChaveExibivel(item.Chave, opcoes.UsaMarcadoresGmail(grupo.Key))
                    ? item.Chave : "Etiqueta indisponível");
                if (!nomes.Contains(rotulo)) nomes.Add(rotulo);
                var nome = homonima ? $"{marca!.Nome} · {item.Chave}" : marca?.Nome ?? rotulo;
                detalhes.Add(nome + " · " + (conta?.Endereco ?? "conta indisponível") +
                    (conta != null && !central.Ativa(conta.Id) ? " (pausada)" : ""));
            }
        }
        var titulo = nomes.Count == 1 ? nomes[0] : $"{nomes[0]} +{nomes.Count - 1}";
        return new(titulo, "Alterar analista de Meus processos\n" + string.Join("\n", detalhes));
    }

    internal async Task ConfigurarAnalistaAsync()
    {
        if (!Ativa || XamlRoot == null) return;
        var opcoes = Opcoes;
        var mensagens = resumos.Concat(contextoMensagens.Values).Concat(conversa?.Cartoes.Select(c => c.Mensagem) ?? []).ToArray();
        var catalogo = opcoes.Contas.SelectMany(c => opcoes.Catalogo(c.Id, mensagens, ChavesDaEntrada(c.Id))
            .GroupBy(e => e.Nome, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(g => g.Select(e => new OpcaoAnalista(e, c.Endereco, g.Count() > 1)))).OrderByDescending(o => o.Etiqueta.Tipo)
            .ThenBy(o => o.Etiqueta.Ordem).ThenBy(o => o.Nome).ThenBy(o => o.Conta).ToArray();
        var selecao = opcoes.AnalistasDosProcessos.Select(a =>
            a.DoCatalogo(opcoes, catalogo.Select(o => o.Etiqueta))).ToHashSet();
        var todas = new CheckBox { Content = "Mostrar todos os processos, sem filtrar por analista", IsChecked = selecao.Count == 0 };
        AutomationProperties.SetAutomationId(todas, "EmailAnalistaTodos");
        var busca = new TextBox { PlaceholderText = "Pesquisar analista, etiqueta ou conta" };
        AutomationProperties.SetName(busca, busca.PlaceholderText);
        AutomationProperties.SetAutomationId(busca, "EmailAnalistaBusca");
        var lista = new ListView
        {
            MaxHeight = 244, SelectionMode = ListViewSelectionMode.Multiple, IsMultiSelectCheckBoxEnabled = true,
            Style = EstiloEmailRecursos.Obter("PainelSeletorEmail"),
            ItemTemplate = EstiloEmailRecursos.Modelo("OpcaoAnalistaEmail")
        };
        lista.ContainerContentChanging += (_, args) =>
        {
            if (!args.InRecycleQueue && args.Item is OpcaoAnalista opcao)
                AutomationProperties.SetName(args.ItemContainer, opcao.ToString());
        };
        AutomationProperties.SetName(lista, "Etiquetas por conta");
        AutomationProperties.SetAutomationId(lista, "EmailAnalistaEtiquetas");
        var resumo = Legenda("");
        AutomationProperties.SetLiveSetting(resumo, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        bool restaura = false;
        bool existe = opcoes.Vistas.Any(v => v.PorAnalista);
        var conteudo = Campos(Legenda("Escolha as etiquetas que identificam o analista em cada conta. A pasta inclui mensagens com qualquer uma delas, inclusive as herdadas."), busca, lista, todas, resumo);
        var dialogo = new ContentDialog
        {
            Title = "Meus processos", XamlRoot = XamlRoot,
            Content = new ScrollViewer { Content = conteudo, MaxHeight = Math.Clamp(XamlRoot.Size.Height - 242, 140, 486),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = MotorInterface.RecuoRolagemContas },
            PrimaryButtonText = existe ? "Salvar" : "Restaurar pasta", CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.None
        };
        AutomationProperties.SetAutomationId(dialogo, "EmailAnalista");
        void Atualizar()
        {
            bool livre = todas.IsChecked == true;
            var ausentes = selecao.Except(catalogo.Select(e => e.Codigo)).Count();
            bool demais = selecao.GroupBy(x => x.ContaId).Any(g => g.Count() > ConsultaRemota.MaximoChavesEtiquetas);
            dialogo.IsPrimaryButtonEnabled = livre || (selecao.Count > 0 && ausentes == 0 && !demais);
            resumo.Text = catalogo.Length == 0 ? "Crie uma etiqueta ou importe o perfil anterior para escolher um analista." :
                ausentes > 0 ? "Há etiquetas indisponíveis. Marque a opção de mostrar todos para reiniciar a seleção." :
                demais ? $"Escolha até {ConsultaRemota.MaximoChavesEtiquetas} etiquetas em cada conta." :
                livre ? "Todas as contas ativas. A preferência vale só neste computador." :
                selecao.Count == 0 ? "Selecione ao menos uma etiqueta ou marque a opção de mostrar todos." :
                "Neste computador · " + string.Join(", ", catalogo.Where(o => selecao.Contains(o.Codigo))
                    .Select(o => opcoes.Contas.Length == 1 ? o.Nome : $"{o.Nome} ({o.Conta})"));
        }
        void Preencher()
        {
            var termo = busca.Text.Trim();
            // O diálogo permanece no mesmo lugar enquanto a pessoa digita.
            if (termo.Length > 0 && lista.ActualHeight > 0 && lista.MinHeight == 0)
                lista.MinHeight = Math.Min(lista.MaxHeight, lista.ActualHeight);
            else if (termo.Length == 0) lista.MinHeight = 0;
            var visiveis = catalogo.Where(o => termo == "" || Pesquisa.Contem(o.Nome, termo) ||
                Pesquisa.Contem(o.Conta, termo) || Pesquisa.Contem(o.Etiqueta.Chave, termo)).ToArray();
            restaura = true;
            try
            {
                lista.ItemsSource = visiveis;
                foreach (var opcao in visiveis.Where(o => selecao.Contains(o.Codigo))) lista.SelectedItems.Add(opcao);
                lista.Visibility = Ver(catalogo.Length > 0);
            }
            finally { restaura = false; }
            Atualizar();
            if (catalogo.Length > 0 && visiveis.Length == 0) resumo.Text = "Nenhuma etiqueta corresponde a esta pesquisa.";
        }
        busca.TextChanged += (_, _) => Preencher();
        todas.Click += (_, _) =>
        {
            if (todas.IsChecked == true) { selecao.Clear(); Preencher(); }
            else Atualizar();
        };
        lista.SelectionChanged += (_, e) =>
        {
            if (restaura) return;
            foreach (var opcao in e.RemovedItems.OfType<OpcaoAnalista>()) selecao.Remove(opcao.Codigo);
            foreach (var opcao in e.AddedItems.OfType<OpcaoAnalista>()) selecao.Add(opcao.Codigo);
            todas.IsChecked = false;
            Atualizar();
        };
        Preencher();
        if (await dialogos.MostrarAsync(dialogo, Glifos.Pessoas) != ContentDialogResult.Primary || !Ativa) return;
        var escolhidas = todas.IsChecked == true ? [] : selecao.ToArray();
        if (todas.IsChecked != true && escolhidas.Length == 0) return;
        var mapa = opcoes.Contas.ToDictionary(c => c.Id, c => ChavesDaEntrada(c.Id));
        await central.AlterarAsync(p => EtiquetaAnalista.Configurar(p, escolhidas,
            p.Contas.SelectMany(c => p.Catalogo(c.Id, mensagens, mapa.GetValueOrDefault(c.Id))).ToArray()), vida.Token);
        MontarPastas();
        if (paginaAuxiliar == 0 && pesquisa?.Analistas != null && aba is { } atual)
        {
            var origem = atual.Tipo == TipoAbaEmail.Pesquisa ? atual : atual.Origem;
            if (origem?.MeusProcessos == true && navegacao.Abas.Any(a => ReferenceEquals(a, origem)))
            {
                // Os cursores e os resultados anteriores pertencem à seleção antiga. Atualize
                // sem interromper uma resposta em linha que esteja em andamento.
                if (ReferenceEquals(atual, origem)) await PesquisarNaAbaAsync(origem);
                else
                    await NavegarAsync(async ct =>
                    {
                        pesquisa = origem.Consulta(Opcoes);
                        LimparLista();
                        await PesquisarPaginaAsync(origem, pesquisa, null, ct);
                    }, manterLeitura: true);
                if (Aviso.IsOpen) return;
            }
        }
        Informar(escolhidas.Length == 0 ? "Meus processos mostra todos os analistas." :
            "Filtro de Meus processos salvo neste computador.", InfoBarSeverity.Success);
    }
}
