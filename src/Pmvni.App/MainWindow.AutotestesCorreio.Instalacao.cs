using System.Diagnostics;
using Pmvni.Composicao.Web;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Apenas na Sandbox sem rede. Exercita o botão e observa a chamada ao
    // instalador, sem permitir ações externas no computador do desenvolvedor.
    static string EstacaoDoEnsaio()
    {
        var dados = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente);
        if (!Autoteste.Ativo || Environment.UserName != "WDAGUtilityAccount" || string.IsNullOrWhiteSpace(dados) ||
            !Path.GetFullPath(dados).StartsWith(@"C:\EnsaioPMVNI\", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(Path.Combine(dados, "estacao-sintetica")) ||
            Environment.GetEnvironmentVariable("PMVNI_LAB_CORREIO") != null)
            throw new InvalidOperationException("O cenário exige a estação isolada.");
        return dados;
    }

    async Task ConferirAtualizacaoSemPacoteAsync()
    {
        var dados = EstacaoDoEnsaio();
        var estado = File.ReadAllText(Path.Combine(dados, "estacao-sintetica")).Trim();
        if (estado is not ("presente" or "ausente") || inicioCorreio != null || paginaEmail != null)
            throw new InvalidOperationException("O ensaio deve começar com o e-mail fechado.");
        var lancamentos = new List<ProcessStartInfo>();
        LancadorDoKit = lancamentos.Add;
        try
        {
            await IrParaCategoriaAsync(CategoriasAjustes.Kit);
            await VerificarComponentesAsync();
            var leitura = LeituraDoKitAtual ?? throw new InvalidOperationException("Não foi possível ler os componentes.");
            var ids = leitura.Linhas.Select(l => l.Componente.Id).ToHashSet();
            if (!ids.IsSupersetOf(["modelos", "pdf", "poppler", "analise-chatgpt", "plugin-analise-claude"]) ||
                ids.Contains("correio") || leitura.FonteAcessivel != (estado == "presente"))
                throw new InvalidOperationException("Confira a relação dos componentes ou o estado da fonte.");
            var botao = PaginaDeAjustes.BotaoAtualizarTodosComponentes;
            if (!botao.IsEnabled) throw new InvalidOperationException("Atualizar tudo desabilitado.");
            int antes = geracaoComponentes;
            ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
            for (int i = 0; i < 700 && (atualizandoComponente || geracaoComponentes == antes); i++)
                await Task.Delay(100);
            if (geracaoComponentes == antes || atualizandoComponente || !botao.IsEnabled ||
                inicioCorreio != null || paginaEmail != null || LeituraDoKitAtual == null)
                throw new InvalidOperationException("O fluxo de atualização não terminou com o e-mail fechado.");
            if (estado == "presente")
            {
                if (lancamentos.Count != 1 ||
                    !string.Equals(lancamentos[0].FileName, Path.Combine(leitura.KitLocal, "INSTALAR_KIT_PMVNI.exe"),
                        StringComparison.OrdinalIgnoreCase) ||
                    lancamentos[0].ArgumentList.ToArray() is not ["atualizar", "--janela", "--pasta-local", _, "--eventos", _])
                    throw new InvalidOperationException("O Editor não encaminhou a atualização para o kit local.");
            }
            else if (lancamentos.Count != 0)
                throw new InvalidOperationException("O Editor tentou instalar um componente sem kit.");
            await File.WriteAllTextAsync(Path.Combine(dados, "validacao-kit.txt"),
                $"Antes de E-mail. Fonte {estado}. Chamadas ao instalador interceptadas no teste = {lancamentos.Count}. " +
                $"Componentes = {string.Join(", ", ids.Order())}.");
        }
        finally { LancadorDoKit = null; }
        await MudarModuloAsync(Modulo.Relatorios);
    }
}
