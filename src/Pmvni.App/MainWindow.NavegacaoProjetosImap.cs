using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    PaginaProjetosImap? projetosImapCriados;
    bool projetosImapAbertos;
    string? abaAntesDosProjetos;
    Control? focoAntesDosProjetos;

    PaginaProjetosImap PaginaDeProjetosImap => projetosImapCriados ?? CriarPagina(ref projetosImapCriados, pagina =>
    {
        ConectarPaginaProjetosImap(pagina);
        pagina.Voltar += () => MostrarProjetosImap(false);
        Faixa.Integrar(pagina.TopoDaFaixa, Modulo.Relatorios);
        ObservarCabecalho(pagina);
    });

    // Sair pelo trilho ou pelo histórico também invalida respostas e downloads em andamento.
    void OcultarProjetosImap()
    {
        if (!projetosImapAbertos) return;
        projetosImapAbertos = false;
        operacaoProjetosImap++;
        AvisoDaPagina.IsOpen = false;
        focoAntesDosProjetos = null;
        abaAntesDosProjetos = null;
    }

    async Task AbrirProjetosImapAsync()
    {
        if (moduloAtual != Modulo.Relatorios) await MudarModuloAsync(Modulo.Relatorios);
        MostrarProjetosImap(true);
    }

    // O cartão e a pesquisa podem abrir a consulta sobre as folhas ou sobre o formulário.
    // Mudar só a visibilidade preserva a sessão, o rascunho e o andamento da análise.
    void MostrarProjetosImap(bool abrir, IReadOnlyList<Pmvni.Correio.ProjetoImap>? amostra = null)
    {
        if (fechada || moduloAtual != Modulo.Relatorios || projetosImapAbertos == abrir) return;
        var pagina = PaginaDeProjetosImap;
        var abaDeRetorno = abaAntesDosProjetos;
        var focoDeRetorno = focoAntesDosProjetos;
        if (abrir)
        {
            abaAntesDosProjetos = Faixa.AbaAtual;
            focoAntesDosProjetos = Raiz.XamlRoot is { } raiz && FocusManager.GetFocusedElement(raiz)
                is Control { FocusState: FocusState.Keyboard } controle ? controle : null;
            projetosImapAbertos = true;
        }
        else OcultarProjetosImap();

        AtualizarPaginasDeRelatorios();
        RegistrarPaginaVisitada();
        AtualizarComandos();
        if (abrir)
        {
            // Voltar e os demais comandos continuam disponíveis enquanto a pasta é lida.
            if (amostra != null) pagina.Mostrar(amostra);
            else Soltar(() => TentarAsync(() => CarregarProjetosImapAsync(pagina)));
            if (focoAntesDosProjetos != null && FocusManager.FindFirstFocusableElement(pagina) is Control primeiro)
                primeiro.Focus(FocusState.Keyboard);
        }
        else
        {
            if (abaDeRetorno is { } aba) Faixa.EscolherAba(aba);
            if (focoDeRetorno is { IsLoaded: true }) focoDeRetorno.Focus(FocusState.Keyboard);
        }
    }
}
