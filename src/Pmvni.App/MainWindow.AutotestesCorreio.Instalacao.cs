using System.Diagnostics;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio.Migracao;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Pmvni.Composicao.Web;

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

    // O perfil fictício é criado pelo roteiro depois da primeira abertura da versão anterior.
    async Task ConferirTransferenciaEmailAsync(bool reverter)
    {
        var dados = EstacaoDoEnsaio();
        var ct = vidaCorreio.Token;
        await IrParaCategoriaAsync(CategoriasAjustes.Correio);
        var pagina = await AguardarPaginaAsync();
        var central = await CentralAsync();
        if ((central.Opcoes.ImportacaoCorreio != null) != reverter)
            throw new InvalidOperationException("Perfil de ensaio inesperado antes da migração.");
        var migrador = new MigradorCorreio(RaizCorreio);
        if (!reverter && !(await migrador.InventariarAsync(ct)).Encontrado)
            throw new InvalidOperationException("Não foi encontrado o perfil fictício.");
        var execucao = pagina.ExecutarAsync("correio.migracao");

        async Task<ContentDialog> Encontrar(Func<ContentDialog, bool> corresponde)
        {
            for (int n = 0; n < 240; n++)
            {
                await Task.Delay(100, ct);
                if (VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                    .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault(corresponde) is { } d)
                {
                    d.UpdateLayout();
                    return d;
                }
                if (execucao.IsCompleted) { await execucao; break; }
            }
            throw new InvalidOperationException("A etapa da migração não apareceu.");
        }
        static void Pressionar(ContentDialog d, string nome)
        {
            var botao = NosDe(d).OfType<Button>().First(b => b.Name == nome);
            if (!botao.IsEnabled) throw new InvalidOperationException("Ação indisponível na migração.");
            ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
        }
        if (!reverter)
            Pressionar(await Encontrar(d => d.PrimaryButtonText == "Copiar e importar"), "PrimaryButton");
        var relatorio = await Encontrar(d => d.SecondaryButtonText == "Reverter");
        if (central.Opcoes.Contas is not [{ Ativa: false, Endereco: "ana@exemplo.invalid" } conta] ||
            central.Ativa(conta.Id) || conta.Identidades.Length != 1 ||
            !conta.Identidades[0].Assinatura.Contains("Equipe de ensaio", StringComparison.Ordinal) ||
            central.Opcoes.Etiquetas is not [{ Chave: "dono", Nome: "PROCESSOS EQUIPE A", Cor: "#123456" }] ||
            await migrador.UltimoAsync(central, ct) is not { Encontrado: true } copia ||
            !File.Exists(Path.Combine(copia.Backup, "Perfil", "prefs.js")))
            throw new InvalidOperationException("Confira a conta inativa, a assinatura, a etiqueta e a cópia de segurança.");
        if (reverter)
        {
            Pressionar(relatorio, "SecondaryButton");
            Pressionar(await Encontrar(d => d.PrimaryButtonText == "Reverter"), "PrimaryButton");
        }
        else relatorio.Hide();
        await execucao.WaitAsync(TimeSpan.FromSeconds(20), ct);
        if (reverter && (central.Opcoes.ImportacaoCorreio != null || central.Opcoes.Contas.Length > 0 ||
            central.Opcoes.Etiquetas.Length > 0 || !Directory.Exists(copia.Backup)))
            throw new InvalidOperationException("A reversão do perfil não preservou o estado esperado.");
        await File.WriteAllTextAsync(Path.Combine(dados, reverter ? "reversao.txt" : "migracao.txt"),
            Path.GetFileName(copia.Backup), ct);
        await MudarModuloAsync(Modulo.Relatorios);
    }
}
