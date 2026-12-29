using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

internal sealed record AtalhoWhatsApp(string Nome, string Texto);
internal sealed record ConfiguracaoAtendimento(bool Ativo, string IdAtivo, IReadOnlyList<AtendenteWhatsApp> Atendentes,
    string Setor, string Modelo, IReadOnlyList<AtalhoWhatsApp> Atalhos);

public sealed partial class MainWindow
{
    const string ModeloPadraoAtendimento = "*Atendimento: {atendente} | {empresa}*";
    static readonly Lazy<string> MotorAtendimento = new(() =>
    {
        using var recurso = typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App.atendimento-whatsapp.js")!;
        using var leitor = new StreamReader(recurso);
        return "(" + leitor.ReadToEnd() + "\n)";
    });
    static string ArquivoAtendimento => Path.Combine(PastaWhatsApp, "atendimento.json");
    ConfiguracaoAtendimento? atendimento;
    MenuFlyout? menuAtendimento;
    bool atendimentoPronto, editandoAtendimento;

    // Uma migração pode aguardar a escolha de quem atende. O compositor bloqueia
    // o envio nessa situação e o formulário exige a seleção para salvar.
    static bool AtendimentoValido(ConfiguracaoAtendimento? c, bool permitirPendente = false) =>
        c is { Atendentes: not null, Atalhos: not null, IdAtivo: not null, Setor: not null }
        && !string.IsNullOrWhiteSpace(c.Modelo)
        && c.Atendentes.All(a => a != null && !string.IsNullOrWhiteSpace(a.Id) && !string.IsNullOrWhiteSpace(a.Nome))
        && c.Atendentes.DistinctBy(a => a.Id).Count() == c.Atendentes.Count
        && (c.IdAtivo.Length == 0 ? !c.Ativo || permitirPendente : c.Atendentes.Any(a => a.Id == c.IdAtivo))
        && (!string.IsNullOrWhiteSpace(c.Setor) || !string.IsNullOrWhiteSpace(c.Modelo.Replace("{empresa}", "")))
        && c.Atalhos.All(a => a?.Texto != null && !string.IsNullOrWhiteSpace(a.Nome))
        && JsonSerializer.SerializeToUtf8Bytes(c, JsonBackupAtendimento).Length <= LimiteBackupAtendimento;

    // As versões anteriores usavam quebras no início do modelo como separador.
    // A linha em branco agora é responsabilidade exclusiva do compositor.
    static string ModeloAtendimento(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? ModeloPadraoAtendimento : texto.Trim().ReplaceLineEndings("\n");

    static ConfiguracaoAtendimento? LerAtendimento()
    {
        if (!File.Exists(ArquivoAtendimento)) return null;
        using var arquivo = File.OpenRead(ArquivoAtendimento);
        if (arquivo.Length > LimiteBackupAtendimento) throw new InvalidDataException();
        var c = JsonSerializer.Deserialize<ConfiguracaoAtendimento>(arquivo) ?? throw new InvalidDataException();
        c = c with { Modelo = ModeloAtendimento(c.Modelo) };
        return AtendimentoValido(c, permitirPendente: true) ? c : throw new InvalidDataException();
    }

    static void GravarAtendimento(ConfiguracaoAtendimento c, bool permitirPendente = false)
    {
        if (!AtendimentoValido(c, permitirPendente)) throw new InvalidDataException();
        Directory.CreateDirectory(PastaWhatsApp);
        Ajustes.GravarPreferencias(ArquivoAtendimento, JsonSerializer.SerializeToNode(c)!.AsObject());
    }

    async Task PrepararAtendimentoAsync(CoreWebView2Profile perfil)
    {
        ConfiguracaoAtendimento? salva = null;
        bool danificada = false;
        try { salva = await Task.Run(LerAtendimento); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            RegistroErros.Gravar("whatsapp.atendimento.ler", e);
            danificada = true;
            AvisarWhatsApp(InfoBarSeverity.Warning, "Confira o atendimento", "Não foi possível ler as opções salvas. Selecione o atendente antes de enviar.");
        }
        if (salva == null)
        {
            var equipe = await AtendentesWhatsAppAsync();
            var padrao = new ConfiguracaoAtendimento(true, danificada ? "" : equipe.IdAtivo, equipe.Atendentes,
                "Setor de Análise e Aprovação de Projetos", ModeloPadraoAtendimento,
                [new("📍 Endereço", ""), new("📞 Telefone", ""), new("🌐 Site", ""), new("📄 Catálogo", "")]);
            atendimento = await ImportarAtendimentoAsync(perfil, padrao, !danificada);
            // Sem preferências anteriores, releia a equipe do kit até a primeira personalização.
            if (!danificada && atendimento != padrao) await Task.Run(() => GravarAtendimento(atendimento, permitirPendente: true));
        }
        else atendimento = await ImportarAtendimentoAsync(perfil, salva, false);
    }

    static string RotuloAtendimento(ConfiguracaoAtendimento c, AtendenteWhatsApp a)
    {
        var texto = c.Modelo.Replace("{atendente}", a.Nome).Replace("{empresa}", c.Setor)
            .ReplaceLineEndings(" ").Trim(' ', '*', '_', '~');
        return texto.Contains(a.Nome, StringComparison.Ordinal) ? texto : a.Nome;
    }

    bool PaginaAtendimento(CoreWebView2 core) =>
        !fechada && NucleoWhatsApp == core && PendenciasWhatsApp.EhWhatsApp(core.Source);

    // A página só recebe as regras usadas no compositor. O Editor mantém as opções e os menus.
    static async Task<bool> ExecutarAtendimentoAsync(CoreWebView2 core, string acao, object? dados = null) =>
        await core.ExecuteScriptAsync(MotorAtendimento.Value + "(" + JsonSerializer.Serialize(acao) + "," +
            JsonSerializer.Serialize(dados) + ")") == "true";

    async Task AtualizarAtendimentoAsync(CoreWebView2 core)
    {
        if (!PaginaAtendimento(core) || atendimento is not { } c) return;
        var pagina = navegacaoWhatsApp;
        var ativo = c.Atendentes.FirstOrDefault(a => a.Id == c.IdAtivo);
        var ok = await ExecutarAtendimentoAsync(core, "configurar", new
        {
            enabled = c.Ativo, activeAttendantId = c.IdAtivo,
            attendants = c.Atendentes.Select(a => new { id = a.Id, name = a.Nome }),
            companyName = c.Setor, signatureTemplate = c.Modelo
        });
        if (pagina != navegacaoWhatsApp || atendimento != c || !PaginaAtendimento(core)) return;
        atendimentoPronto = ok;
        Faixa.EstadoAtendimento(ok, c.Ativo, ativo == null ? "" : RotuloAtendimento(c, ativo));
    }

    async Task SalvarAtendimentoAsync(CoreWebView2 core, ConfiguracaoAtendimento novo)
    {
        try { await Task.Run(() => GravarAtendimento(novo)); }
        catch (Exception e)
        {
            RegistroErros.Gravar("whatsapp.atendimento.gravar", e);
            AvisarWhatsApp(InfoBarSeverity.Warning, "Atendimento", "Não foi possível salvar. A configuração anterior continua em uso.");
            return;
        }
        atendimento = novo;
        await AtualizarAtendimentoAsync(core);
    }

    async Task ComandoAtendimentoAsync(string acao, Button? botao)
    {
        menuAtendimento?.Hide();
        if (acao == "fechar" || editandoAtendimento || NucleoWhatsApp is not { } core || !PaginaAtendimento(core) ||
            !atendimentoPronto || atendimento is not { } c || moduloAtual != Modulo.WhatsApp) return;
        if (acao is "opcoes" or "configurar-atalhos")
        {
            editandoAtendimento = true;
            try
            {
                if (await EditarAtendimentoAsync(c, acao == "configurar-atalhos") is { } novo) await SalvarAtendimentoAsync(core, novo);
            }
            finally { editandoAtendimento = false; }
            return;
        }
        if (!c.Ativo || botao == null) return;
        var menu = PartesDoMotor.CriarMenu();
        if (acao == "atendente")
        {
            foreach (var pessoa in c.Atendentes)
            {
                var item = new ToggleMenuFlyoutItem { Text = pessoa.Nome, IsChecked = pessoa.Id == c.IdAtivo };
                item.Click += (_, _) => Soltar(() => SalvarAtendimentoAsync(core, c with { IdAtivo = pessoa.Id }));
                menu.Items.Add(item);
            }
        }
        else if (acao == "atalhos")
        {
            foreach (var atalho in c.Atalhos.Where(a => !string.IsNullOrWhiteSpace(a.Texto)))
            {
                var item = new MenuFlyoutItem { Text = atalho.Nome };
                item.Click += (_, _) => Soltar(async () =>
                {
                    if (!PaginaAtendimento(core) || moduloAtual != Modulo.WhatsApp) return;
                    webWhatsApp?.Focus(FocusState.Programmatic);
                    await ExecutarAtendimentoAsync(core, "atalho", atalho.Texto);
                });
                menu.Items.Add(item);
            }
        }
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        var configurar = new MenuFlyoutItem { Text = acao == "atendente" ? "Configurar equipe…" : "Configurar atalhos…" };
        configurar.Click += (_, _) => Soltar(() => ComandoAtendimentoAsync(acao == "atalhos" ? "configurar-atalhos" : "opcoes", null));
        menu.Items.Add(configurar);
        menu.Closed += (_, _) => { if (menuAtendimento == menu) menuAtendimento = null; };
        menuAtendimento = menu;
        menu.ShowAt(botao);
    }
}
