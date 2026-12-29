using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Executado antes de restaurar extensões e navegar. O controle temporário usa exclusivamente
    // o perfil do WhatsApp deste Editor. Nem os dados da extensão nem o registro são apagados.
    async Task<ConfiguracaoAtendimento> ImportarAtendimentoAsync(
        CoreWebView2Profile perfil, ConfiguracaoAtendimento padrao, bool importar)
    {
        var instaladas = await perfil.GetBrowserExtensionsAsync();
        if (!instaladas.Any(e => e.IsEnabled)) return padrao;
        var anteriores = LerExtensoesWhatsApp().Where(EhAtendimentoAntigo)
            .Select(g => g.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ativas = instaladas.Where(e => e.IsEnabled && (EhAtendimentoAntigo(e.Id) || anteriores.Contains(e.Id)))
            .OrderByDescending(e => EhAtendimentoAntigo(e.Id)).ToArray();
        if (ativas.Length == 0) return padrao;

        var esperado = PastaDados.PerfisWeb.WhatsApp;
        if (!perfil.ProfilePath.StartsWith(Path.TrimEndingDirectorySeparator(esperado.Pasta) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) ||
            (esperado.Nome is not null && !string.Equals(esperado.Nome, perfil.ProfileName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("O perfil recebido não pertence ao WhatsApp do Editor.");

        try
        {
            if (!importar) return padrao;
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var dados = await LerAtendimentoAnteriorAsync(perfil, ativas[0].Id, prazo.Token);
            return MesclarAtendimento(padrao, dados);
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("whatsapp.atendimento.importar", e);
            AvisarWhatsApp(InfoBarSeverity.Warning, "Não foi possível importar as preferências de atendimento",
                "Confira o atendente, a assinatura e os atalhos nas configurações do WhatsApp. Os dados anteriores foram mantidos.");
            return padrao;
        }
        finally
        {
            // O Editor só pode iniciar o atendimento integrado se nenhum script anterior continuar ativo.
            await Task.WhenAll(ativas.Select(async extensao => await extensao.EnableAsync(false)));
        }
    }

    async Task<AtendimentoAnterior> LerAtendimentoAnteriorAsync(CoreWebView2Profile perfil, string id, CancellationToken ct)
    {
        var pagina = $"chrome-extension://{id}/popup.html";
        var temporario = new WebView2 { Visibility = Visibility.Collapsed, IsHitTestVisible = false, IsTabStop = false };
        AreaWhatsApp.Children.Add(temporario);
        try
        {
            await IniciarWebViewWhatsAppAsync(temporario).WaitAsync(ct);
            var core = temporario.CoreWebView2;
            if (!string.Equals(core.Profile.ProfilePath, perfil.ProfilePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("O perfil de atendimento mudou durante a importação.");
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != pagina;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (sender, e) =>
            {
                if (e.Request.Uri != pagina || e.ResourceContext != CoreWebView2WebResourceContext.Document)
                    e.Response = sender.Environment.CreateWebResourceResponse(null, 403, "Forbidden", "Cache-Control: no-store");
            };
            var pronta = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, e) => pronta.TrySetResult(e.IsSuccess);
            core.Navigate(pagina);
            if (!await pronta.Task.WaitAsync(ct) || core.Source != pagina)
                throw new IOException("Não foi possível abrir a página local de atendimento.");

            var resposta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.WebMessageReceived += (_, e) =>
            {
                if (e.Source == pagina && core.Source == pagina) resposta.TrySetResult(e.WebMessageAsJson);
            };
            // A versão anterior dividia as preferências entre local e a cópia de sync do perfil.
            // Não solicitar histórico de conversas, credenciais, backup nem dados da conta.
            var leitura = $$"""
                (() => {
                  if (location.href !== {{JsonSerializer.Serialize(pagina)}} || chrome.runtime?.id !== location.hostname) return false;
                  const campos = ["attendants", "companyName", "signatureEnabled", "signatureTemplate",
                    "signatureCooldownMinutes", "signatureEveryMessages", "conversationResetMinutes", "shortcuts"];
                  Promise.all([
                    chrome.storage.local.get([...campos, "enabled", "activeAttendantId", "attendantName"]),
                    chrome.storage.sync.get(campos)
                  ]).then(([local, lista]) => chrome.webview.postMessage({...local, ...lista}))
                    .catch(() => chrome.webview.postMessage(null));
                  return true;
                })();
                """;
            if (await core.ExecuteScriptAsync(leitura).AsTask().WaitAsync(ct) != "true")
                throw new IOException("O armazenamento local de atendimento está indisponível.");
            var json = await resposta.Task.WaitAsync(ct);
            return JsonSerializer.Deserialize<AtendimentoAnterior>(json, JsonSerializerOptions.Web)
                ?? throw new InvalidDataException("O navegador não retornou as preferências.");
        }
        finally
        {
            AreaWhatsApp.Children.Remove(temporario);
            temporario.Close();
        }
    }

    sealed record PessoaAnterior(string? Id, string? Name);
    sealed record AtalhoAnterior(string? Label, string? Text);
    sealed record AtendimentoAnterior(bool? Enabled, string? ActiveAttendantId, string? AttendantName,
        PessoaAnterior?[]? Attendants, string? CompanyName, bool? SignatureEnabled, string? SignatureTemplate,
        int? SignatureCooldownMinutes, int? SignatureEveryMessages, int? ConversationResetMinutes, AtalhoAnterior?[]? Shortcuts);

    static ConfiguracaoAtendimento MesclarAtendimento(ConfiguracaoAtendimento padrao, AtendimentoAnterior dados)
    {
        static string Chave(string nome)
        {
            var chave = FiltroNavegacao.Normalizar(nome);
            var partes = chave.Split(' ', 2);
            return partes.Length == 2 && partes[0].TrimEnd('.') is "arq" or "eng" or "arquiteto" or "arquiteta" or "engenheiro" or "engenheira"
                ? partes[1] : chave;
        }

        var equipe = padrao.Atendentes.ToList();
        var setor = dados.CompanyName?.Trim();
        var nomeFormatado = false;
        string? Incluir(string? nome)
        {
            if (string.IsNullOrWhiteSpace(nome)) return null;
            nome = nome.Trim();
            // Algumas instalações guardavam o cabeçalho inteiro como nome da pessoa.
            const string prefixo = "Atendimento:";
            var cabecalho = nome.Trim(' ', '*', '_', '~');
            var separador = cabecalho.IndexOf('|');
            if (separador > prefixo.Length && cabecalho.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(setor)) setor = cabecalho[(separador + 1)..].Trim();
                nome = cabecalho[prefixo.Length..separador].Trim();
                nomeFormatado = true;
            }
            var chave = Chave(nome);
            if (chave.Length == 0) return null;
            if (equipe.FirstOrDefault(p => Chave(p.Nome) == chave) is { } cadastrado) return cadastrado.Id;
            var novo = new AtendenteWhatsApp(Guid.NewGuid().ToString("N"), nome);
            equipe.Add(novo);
            return novo.Id;
        }

        string? anterior = null;
        foreach (var pessoa in dados.Attendants ?? [])
        {
            if (pessoa is null) continue;
            var id = Incluir(pessoa.Name);
            if (!string.IsNullOrEmpty(pessoa.Id) && pessoa.Id == dados.ActiveAttendantId) anterior = id;
        }
        anterior ??= Incluir(dados.AttendantName);

        var atalhos = new List<AtalhoWhatsApp>();
        var nomes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var atalho in dados.Shortcuts ?? [])
        {
            if (atalho?.Label?.Trim() is not { Length: > 0 } rotulo) continue;
            var nome = rotulo;
            for (var i = 2; !nomes.Add(nome); i++) nome = $"{rotulo} ({i})";
            atalhos.Add(new AtalhoWhatsApp(nome, atalho.Text ?? ""));
        }
        var modelo = dados.SignatureTemplate;
        if (string.IsNullOrWhiteSpace(modelo) || (nomeFormatado && modelo.Trim().Trim('*') == "{atendente}"))
            modelo = padrao.Modelo;
        // Reutilize as coleções oficiais quando não houve personalização. O chamador só
        // grava uma configuração própria da estação se ela for diferente da original.
        return padrao with
        {
            Ativo = dados.Enabled ?? padrao.Ativo,
            IdAtivo = padrao.IdAtivo.Length > 0 ? padrao.IdAtivo : anterior ?? "",
            Atendentes = equipe.Count == padrao.Atendentes.Count ? padrao.Atendentes : equipe,
            Setor = string.IsNullOrEmpty(setor) ? padrao.Setor : setor,
            Assinar = dados.SignatureEnabled ?? padrao.Assinar,
            Modelo = modelo,
            IntervaloMinutos = dados.SignatureCooldownMinutes is int intervalo && intervalo >= 0 ? intervalo : padrao.IntervaloMinutos,
            Frequencia = dados.SignatureEveryMessages is int frequencia && frequencia >= 0 ? frequencia : padrao.Frequencia,
            ReinicioMinutos = dados.ConversationResetMinutes is int reinicio && reinicio >= 0 ? reinicio : padrao.ReinicioMinutos,
            Atalhos = dados.Shortcuts is null || padrao.Atalhos.SequenceEqual(atalhos) ? padrao.Atalhos : atalhos
        };
    }
}
