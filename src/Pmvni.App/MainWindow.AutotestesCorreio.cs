using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task<PaginaCorreio> AguardarPaginaAsync()
    {
        if (!Autoteste.Ativo || aberturaEmail == null) throw new InvalidOperationException("O e-mail não iniciou no autoteste.");
        await aberturaEmail.WaitAsync(TimeSpan.FromSeconds(40));
        Raiz.UpdateLayout();
        return paginaEmail ?? throw new InvalidOperationException("O e-mail não montou a página nativa.");
    }

    async Task ConferirComandosDoCorreioAsync()
    {
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        if (pagina.FindName("Lista") is not ListView || pagina.FindName("Historico") is not ListView ||
            pagina.FindName("Abas") is not TabView { TabItems.Count: >= 1 } ||
            pagina.FindName("Entrada") is not TabViewItem { IsClosable: false } ||
            AreaDeLeituraCorreio.Children.Single() != pagina)
            throw new InvalidOperationException("Lista, conversa, aba fixa ou contêiner do e-mail não disponível.");
        var comandos = Faixas.Comandos(PaginaCorreio.FaixaEmail()).Where(c => c.Id.StartsWith("correio.", StringComparison.Ordinal)).ToArray();
        if (comandos.Length < 36 || comandos.Any(c => !manipuladores.ContainsKey(c.Id)) ||
            pagina.Habilitado(ComandosApp.CorreioExcluir) || pagina.Habilitado(ComandosApp.CorreioResponder))
            throw new InvalidOperationException("A faixa não corresponde aos comandos e à seleção inicial.");
        var central = await CentralAsync();
        if (central.Opcoes.Contas.Length == 0)
        {
            if (pagina.Categoria != "settings" || pagina.Habilitado(ComandosApp.CorreioNovo) ||
                pagina.Habilitado(ComandosApp.CorreioAtualizar) || !pagina.Habilitado("correio.contas") ||
                !NosDe(pagina).OfType<Button>().Any(b => b.Content is "Adicionar conta"))
                throw new InvalidOperationException("Instalação limpa sem acesso aos ajustes de conta.");
            await pagina.ExecutarAsync("correio.contas");
            if (pagina.FindName("Auxiliar") is not Grid { Children.Count: 1, Visibility: Visibility.Visible })
                throw new InvalidOperationException("A abertura de Contas sobrepôs painéis.");
        }
    }

    async Task ConferirBuscaCorreioAsync()
    {
        if (paginaEmail?.FindName("Lista") is ListView lista) lista.Focus(FocusState.Keyboard);
        var comando = Atalhos.Comando("Ctrl+K", Modulo.Correio) ?? throw new InvalidOperationException("Ctrl+K ausente.");
        await ExecutarComandoAsync(comando);
        if (PesquisaCorreio.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Ctrl+K não abriu a busca do e-mail.");
        TermoDeBuscaCorreio.Text = "de:ana tem:anexo etiqueta:Urgente";
        AjustarBuscaDoCorreio(204);
        if (PesquisaCorreio.Visibility != Visibility.Visible || PesquisaCorreio.Width > 204 ||
            Pesquisa.Interpretar(TermoDeBuscaCorreio.Text) is not { Remota.De: "ana", Anexos: true, Etiqueta: "Urgente" })
            throw new InvalidOperationException("Filtro composto ou dimensão de busca incorreta.");
        FecharBuscaDoCorreio();
        if (TermoDeBuscaCorreio.Text.Length > 0 || PesquisaCorreio.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("A busca do correio não foi encerrada.");
    }

    async Task ConferirArranqueDoCorreioAsync()
    {
        var voltar = moduloAtual == Modulo.Correio ? Modulo.Relatorios : moduloAtual;
        await IrParaCategoriaAsync(CategoriasAjustes.Correio);
        var ajustesEmail = await AguardarPaginaAsync();
        if (PaginaDeAjustes.AreaPreferenciasCorreio.Children.Single() != ajustesEmail ||
            ajustesEmail.Categoria != "settings" || AreaDeLeituraCorreio.Children.Count != 0)
            throw new InvalidOperationException("Os ajustes do e-mail precisam funcionar mesmo antes de entrar no módulo.");
        var servico = await CentralAsync();
        await MudarModuloAsync(Modulo.Correio);
        var painel = await AguardarPaginaAsync();
        if (ReferenceEquals(painel, ajustesEmail) || !ReferenceEquals(servico, await CentralAsync()) ||
            PainelDoCorreio.Visibility != Visibility.Visible || PaginaDeAjustes.AreaPreferenciasCorreio.Children.Count > 0)
            throw new InvalidOperationException("A troca de área não preservou a sessão única do e-mail.");
        if (servico.Opcoes.Contas.Length > 0 && painel.FindName("Lista") is not ListView { Items.Count: > 0 })
            throw new InvalidOperationException("A caixa de laboratório não apresentou mensagens.");
        var material = SystemBackdrop as FundoDaJanela;
        await MudarModuloAsync(voltar);
        if (material != null && (!ReferenceEquals(SystemBackdrop, material) || material.AcrilicoAtivo))
            throw new InvalidOperationException("O fundo da janela foi recriado ou não voltou ao material do módulo anterior.");
        if (paginaEmail != null || AreaDeLeituraCorreio.Children.Count != 0 || PainelDoCorreio.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Controles de leitura retidos depois de sair do módulo.");
    }
}
