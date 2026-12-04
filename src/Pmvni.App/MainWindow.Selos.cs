using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Acompanhamento;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Selos de pendentes nos ícones do trilho (2026-12-04, pedido do usuário, como os do iPhone):
/// E-mail = não lidas das caixas de entrada (campo <c>unread</c> que a extensão do correio grava em pmvni-ui-status.json; a leitura fica
/// em MainWindow.CorreioEstado.cs); Essencial = o quadro "Encaminhados para meu grupo" da mesa; Acompanhamento = linhas da planilha há
/// mais de <see cref="DiasParaSeloDoAcompanhamento"/> dias sem atualização. Nada aqui roda na abertura do Editor: um relógio de 10 s
/// começa depois de a janela carregar; disco e rede ficam fora da thread da interface; tudo para ao fechar.</summary>
public sealed partial class MainWindow
{
    /// <summary>O selo do Acompanhamento conta as linhas com MAIS dias sem atualização do que isto.</summary>
    const int DiasParaSeloDoAcompanhamento = 40;

    static readonly TimeSpan PrimeiraLeituraDoAcompanhamento = TimeSpan.FromSeconds(10);
    static readonly TimeSpan PrimeiraLeituraDoEssencial = TimeSpan.FromSeconds(20);
    /// <summary>De quanto em quanto tempo a planilha é reconferida (data e tamanho do arquivo) e o Essencial invisível é aberto.</summary>
    static readonly TimeSpan IntervaloDosSelos = TimeSpan.FromMinutes(5);
    /// <summary>Com o módulo Essencial já aberto na mesa, a leitura é só um script na página: pode ser mais frequente.</summary>
    static readonly TimeSpan IntervaloDoEssencialAberto = TimeSpan.FromMinutes(1);
    static readonly TimeSpan EsperaDaMesa = TimeSpan.FromSeconds(30);

    DispatcherTimer? relogioSelos;
    DateTime inicioDosSelos;
    readonly HashSet<string> errosDeSeloGravados = new(StringComparer.Ordinal);

    void IniciarSelos()
    {
        // Captura e autoteste não leem planilha nem abrem site por causa do selo (a captura mostra valores fictícios).
        if (relogioSelos is not null || fechada || Autoteste.Ativo || Argumentos.Atual.Captura is not null) return;
        inicioDosSelos = DateTime.UtcNow;
        relogioSelos = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        relogioSelos.Tick += (_, _) => BaterSelos();
        relogioSelos.Start();
    }

    void PararSelos()
    {
        relogioSelos?.Stop();
        relogioSelos = null;
        FecharNavegadorDoSelo();
    }

    void BaterSelos()
    {
        if (fechada) { PararSelos(); return; }
        // Roteiro e autoteste (trava de programas): nada é lido nem aberto.
        if (TravaDeProgramas.Permitidos is not null) return;
        var agora = DateTime.UtcNow;
        var desdeOInicio = agora - inicioDosSelos + TimeSpan.FromSeconds(1);   // folga do relógio: o tique dos 10 s vale como 10 s
        if (desdeOInicio >= PrimeiraLeituraDoAcompanhamento && agora - conferiuSeloDoAcompanhamentoEm >= IntervaloDosSelos)
            _ = AtualizarSeloDoAcompanhamentoAsync();
        if (desdeOInicio >= PrimeiraLeituraDoEssencial) _ = AtualizarSeloDoEssencialAsync();
    }

    void GravarErroDeSelo(string origem, Exception e)
    {
        // No máximo uma vez por sessão por tipo de falha.
        if (errosDeSeloGravados.Add(origem + "|" + e.GetType().FullName)) RegistroErros.Gravar(origem, e);
    }

    // ---------- Acompanhamento: linhas há mais de 40 dias sem atualização ----------

    DateTime conferiuSeloDoAcompanhamentoEm;
    bool contandoSeloDoAcompanhamento, recontarSeloDoAcompanhamento;
    /// <summary>O que a última contagem leu: arquivo, data/tamanho e o dia (os dias sem atualização mudam à meia-noite).</summary>
    (string Caminho, DateTime Gravado, long Tamanho, DateTime Dia)? contadoNoSeloDoAcompanhamento;

    /// <summary>Conta em segundo plano, lendo o arquivo por conta própria: não toca na página do módulo nem no estado dele (a planilha
    /// pode nem ter sido aberta ainda). Se o arquivo não mudou desde a última contagem (e o dia é o mesmo), não relê. Chamado pelo
    /// relógio (10 s depois de abrir e a cada 5 min) e sempre que o módulo relê a planilha (o que inclui a vigia de arquivo dele).</summary>
    async Task AtualizarSeloDoAcompanhamentoAsync()
    {
        if (fechada || relogioSelos is null) return;
        if (contandoSeloDoAcompanhamento) { recontarSeloDoAcompanhamento = true; return; }
        contandoSeloDoAcompanhamento = true;
        try
        {
            do
            {
                recontarSeloDoAcompanhamento = false;
                conferiuSeloDoAcompanhamentoEm = DateTime.UtcNow;
                var caminho = ajustes.PlanilhaAcompanhamento;
                if (string.IsNullOrWhiteSpace(caminho))
                {
                    contadoNoSeloDoAcompanhamento = null;
                    TrilhoModulos.DefinirSelo(Modulo.Acompanhamento, null, null);
                    continue;
                }
                var hoje = DateTime.Today;
                var antes = contadoNoSeloDoAcompanhamento;
                var (chave, igual, quantidade) = await Task.Run(() =>
                {
                    if (Carimbo(caminho) is not { } c) return (((string, DateTime, long, DateTime)?)null, false, (int?)null);
                    (string, DateTime, long, DateTime)? nova = (caminho, c.Item1, c.Item2, hoje);
                    if (antes is { } a && string.Equals(a.Caminho, caminho, StringComparison.OrdinalIgnoreCase)
                        && a.Gravado == c.Item1 && a.Tamanho == c.Item2 && a.Dia == hoje) return (nova, true, null);
                    try { return (nova, false, Contagens.ComMaisDeDias(LeitorPlanilha.LerTodas(caminho), hoje, DiasParaSeloDoAcompanhamento)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
                    {
                        // Presa por outro programa, fora da rede ou fora do modelo: sem selo; a próxima conferência tenta de novo.
                        return (null, false, null);
                    }
                });
                if (fechada) return;
                // A planilha foi trocada em Ajustes durante a leitura: conta a nova.
                if (!string.Equals(caminho, ajustes.PlanilhaAcompanhamento, StringComparison.OrdinalIgnoreCase)) { recontarSeloDoAcompanhamento = true; continue; }
                if (igual) continue;
                contadoNoSeloDoAcompanhamento = quantidade is null ? null : chave;
                TrilhoModulos.DefinirSelo(Modulo.Acompanhamento, quantidade,
                    quantidade is { } n ? SeloDePendentes.SemAtualizacao(n, DiasParaSeloDoAcompanhamento) : null);
            }
            while (recontarSeloDoAcompanhamento && !fechada);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { GravarErroDeSelo("acompanhamento.selo", e); }
        finally { contandoSeloDoAcompanhamento = false; }
    }

    // ---------- Essencial: "Encaminhados para meu grupo" da mesa ----------

    bool lendoSeloDoEssencial;
    DateTime leuEssencialAbertoEm, abriuEssencialDoSeloEm;
    WebView2? navegadorDoSelo;

    /// <summary>Lê o quadro da mesa: <c>{login:true}</c> com campo de senha à vista; <c>{fora:true}</c> fora da mesa; <c>{}</c> enquanto a
    /// mesa não renderizou; <c>{ok:true,n}</c> com o número. O número é o primeiro inteiro do cartão que contém a legenda (subindo até
    /// três níveis); um contêiner com mais texto e vários números já é a mesa inteira e não vale.</summary>
    const string LerEncaminhados = """
        () => {
          if (location.origin !== 'https://vendanova.essencialbpms.com.br' || document.readyState === 'loading') return {};
          if ([...document.querySelectorAll('input[type=password]')].some(e => e.getClientRects().length)) return {login:true};
          if (!location.hash.toLowerCase().startsWith('#!/minhamesa')) return {fora:true};
          const norm = t => (t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
          const alvo = 'encaminhados para meu grupo';
          for (const e of document.querySelectorAll('body *')) {
            if (e.childElementCount > 2 || !e.getClientRects().length) continue;
            const proprio = e.textContent;
            if (!proprio || proprio.length > 80 || norm(proprio) !== alvo) continue;
            let p = e;
            for (let i = 0; i < 3 && p.parentElement; i++) {
              p = p.parentElement;
              const texto = norm(p.innerText || p.textContent);
              if (texto.includes('{{')) break;
              const resto = texto.split(alvo).join(' ');
              const numeros = resto.match(/\d[\d.]*/g) || [];
              if (/[a-z]/.test(resto) && numeros.length !== 1) break;
              if (numeros.length) {
                const n = parseInt(numeros[0].replace(/\./g, ''), 10);
                if (Number.isFinite(n)) return {ok:true, n};
              }
            }
          }
          return {};
        }
        """;

    enum MesaLida { Carregando, Login, Fora, Numero }

    static async Task<(MesaLida Estado, int Numero)> LerMesaAsync(CoreWebView2 core)
    {
        var raw = await core.ExecuteScriptAsync(ScriptsSites.Chamar(LerEncaminhados, null));
        using var json = JsonDocument.Parse(raw);
        var r = json.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return (MesaLida.Carregando, 0);   // página trocando: o script não rodou
        if (r.TryGetProperty("login", out _)) return (MesaLida.Login, 0);
        if (r.TryGetProperty("fora", out _)) return (MesaLida.Fora, 0);
        if (r.TryGetProperty("ok", out _) && r.TryGetProperty("n", out var n) && n.TryGetInt32(out var numero) && numero >= 0) return (MesaLida.Numero, numero);
        return (MesaLida.Carregando, 0);
    }

    void DefinirSeloDoEssencial(int? n) =>
        TrilhoModulos.DefinirSelo(Modulo.Essencial, n, n is { } q ? SeloDePendentes.Encaminhados(q) : null);

    /// <summary>(a) O módulo Essencial já tem navegador e está na mesa: lê dele, sem navegar (a cada minuto). (b) O navegador invisível
    /// do GED nunca é usado: ele fica na tela de protocolos e é das consultas de alvarás. (c) Senão, a cada 5 minutos, um navegador
    /// invisível próprio abre a mesa, lê o número e é fechado em seguida.</summary>
    async Task AtualizarSeloDoEssencialAsync()
    {
        if (fechada || lendoSeloDoEssencial || relogioSelos is null || TravaDeProgramas.Permitidos is not null) return;
        var agora = DateTime.UtcNow;
        var aberto = PaginaDeSites.Existente(Modulo.Essencial);
        var lerAberto = aberto is not null && agora - leuEssencialAbertoEm >= IntervaloDoEssencialAberto;
        var abrirProprio = agora - abriuEssencialDoSeloEm >= IntervaloDosSelos;
        if (!lerAberto && !abrirProprio) return;
        lendoSeloDoEssencial = true;
        try
        {
            if (lerAberto)
            {
                leuEssencialAbertoEm = agora;
                var (estado, numero) = await LerMesaAsync(aberto!);
                if (fechada) return;
                if (estado == MesaLida.Numero)
                {
                    DefinirSeloDoEssencial(numero);
                    abriuEssencialDoSeloEm = agora;   // o número está em dia: o navegador próprio espera a sua vez
                    return;
                }
                // Na tela de login o navegador próprio também cairia nela (mesmo perfil): sem selo, e nova tentativa só na próxima janela.
                if (estado == MesaLida.Login) { DefinirSeloDoEssencial(null); abriuEssencialDoSeloEm = agora; return; }
                if (estado == MesaLida.Carregando) return;   // a mesa ainda está montando: o selo fica como está
            }
            if (!abrirProprio) return;
            // Uma consulta ao GED em curso usa a rede e a memória: o selo espera o próximo tique.
            if (consultaGedAtiva is not null || preparandoGed is { IsCompleted: false }) return;
            abriuEssencialDoSeloEm = agora;
            // Sem sessão possível (o usuário saiu do Essencial em Ajustes): não abre nada.
            if (CofreSites.Saiu(PastaDados.Raiz, Modulo.Essencial)) { DefinirSeloDoEssencial(null); return; }
            DefinirSeloDoEssencial(await LerMesaEmNavegadorProprioAsync());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            GravarErroDeSelo("sites.essencial.selo", e);
            if (!fechada) DefinirSeloDoEssencial(null);
        }
        finally
        {
            FecharNavegadorDoSelo();
            lendoSeloDoEssencial = false;
        }
    }

    void FecharNavegadorDoSelo()
    {
        if (navegadorDoSelo is not { } web) return;
        navegadorDoSelo = null;
        (web.Parent as Panel)?.Children.Remove(web);
        try { web.Close(); } catch (Exception) { }
    }

    /// <summary>Abre o Essencial num WebView2 invisível e temporário (mesmo ambiente, perfil e cookies dos sites; como o GED invisível),
    /// espera a mesa por até 30 s (entra sozinho uma vez com o login guardado) e devolve o número, ou null (sem sessão, sem rede).
    /// Quem chama fecha o navegador (<see cref="FecharNavegadorDoSelo"/>): nada fica aberto.</summary>
    async Task<int?> LerMesaEmNavegadorProprioAsync()
    {
        FecharNavegadorDoSelo();
        var web = new WebView2
        {
            Width = 1400, Height = 900, Opacity = 0, IsHitTestVisible = false, IsTabStop = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(web, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        navegadorDoSelo = web;
        ((Panel)PaginaDeImoveis.Parent).Children.Insert(0, web);   // o mesmo lugar dos outros navegadores invisíveis
        await web.EnsureCoreWebView2Async(await PaginaSites.Ambiente());
        if (fechada || !ReferenceEquals(navegadorDoSelo, web)) return null;
        var core = web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = ConfigSites.PreenchimentoDoNavegador;
        core.Settings.IsGeneralAutofillEnabled = ConfigSites.PreenchimentoDoNavegador;
        core.IsMuted = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;   // nada abre janela por causa do selo
        core.DownloadStarting += (_, e) => e.Cancel = true;
        await PaginaDeSites.PrepararPerfilAsync(core);
        var mesa = Modulos.Endereco(Modulo.Essencial);
        core.Navigate(mesa);
        var inicio = DateTime.UtcNow;
        bool tentouEntrar = false, voltouParaAMesa = false;
        while (DateTime.UtcNow - inicio < EsperaDaMesa)
        {
            await Task.Delay(500);
            if (fechada || !ReferenceEquals(navegadorDoSelo, web)) return null;
            var (estado, numero) = await LerMesaAsync(core);
            if (estado == MesaLida.Numero) return numero;
            if (estado == MesaLida.Login)
            {
                // Sem login guardado: sem selo e sem aviso. Com ele, uma tentativa só; se o site recusar, o prazo acaba na tela de login.
                if (CofreSites.LerLogin(PastaDados.Raiz, Modulo.Essencial) is null) return null;
                if (!tentouEntrar && await PaginaDeSites.EntrarSozinhoAsync(Modulo.Essencial, core)) tentouEntrar = true;
            }
            else if (estado == MesaLida.Fora && !voltouParaAMesa)
            {
                // O login pode cair em outra tela: volta à mesa uma vez.
                voltouParaAMesa = true;
                core.Navigate(mesa);
            }
        }
        return null;
    }
}
