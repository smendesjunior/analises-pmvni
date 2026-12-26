using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    Task MostrarInicioEmailAsync() => NavegarAsync(ct =>
    {
        ct.ThrowIfCancellationRequested();
        paginaAuxiliar = 6;
        situacao = "";
        aba = null;
        pesquisa = null;
        LimparLista();
        Categoria = "inicio";
        Titulo = "E-mail";
        ResumoTopo = "Nenhuma conta configurada";
        MontarAbas();
        Paineis.Visibility = Visibility.Collapsed;
        MenuConta.Visibility = Visibility.Collapsed;
        Auxiliar.Visibility = Visibility.Visible;

        var inicio = new TelaInicial();
        AutomationProperties.SetAutomationId(inicio, "EmailInicio");
        inicio.Definir(Modulo.Correio, "Nenhuma conta configurada",
            "Conecte sua conta ou abra uma mensagem salva neste computador.");
        inicio.AdicionarSecao("Começar",
        [
            new("correio.adicionarConta", "Adicionar conta", "Enviar e receber mensagens pelo Editor.", "correio-adicionar-conta"),
            new("correio.abrir", "Abrir e-mail", "Ler uma mensagem salva em um arquivo .eml.", "relatorio-abrir"),
            new("correio.migracao", "Importar perfil", "Revisar e importar o perfil anterior do Editor.", "correio-importar-perfil"),
        ], maxColunas: 3, larguraMinima: 200, vertical: true);
        inicio.DefinirRodape("Gerencie as contas e as notificações nos ajustes.",
            ("Ajustes do e-mail", Glifos.Engrenagem, "correio.contas"));

        // TelaInicial expõe os cartões em ordem de leitura, seguidos pelo rodapé.
        string[] ids = ["EmailConfigurarConta", "EmailAbrirEml", "EmailMigracao", "EmailAbrirAjustes"];
        foreach (var (botao, id) in inicio.Clicaveis.Zip(ids))
            AutomationProperties.SetAutomationId(botao, id);
        inicio.ComandoEscolhido += id => Fazer(() => ExecutarAsync(id));
        Auxiliar.Children.Add(inicio);
        return Task.CompletedTask;
    });
}
