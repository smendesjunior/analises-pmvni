using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    static readonly string[] AcoesCorreio = ["compose", "refresh", "reply", "forward", "archive", "delete"];
    static readonly string DadosLocaisCorreio =
        Environment.GetEnvironmentVariable(Pmvni.Composicao.Web.PastaDados.VariavelAmbiente) is { Length: > 0 } isolada
            ? Path.GetFullPath(isolada) : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string RaizCorreio = Path.Combine(DadosLocaisCorreio, "PMVNI", "Correio");
    static readonly string CaminhoEstadoCorreio = Path.Combine(RaizCorreio, "Perfil", "pmvni-ui-status.json");
    readonly bool[] acoesCorreioDisponiveis = new bool[AcoesCorreio.Length];
    DateTime ultimaGravacaoEstadoCorreio;
    bool interfaceCorreioPronta;
    bool leituraCorreioIncompleta;
    string motivoEsperaCorreio = "A extensão ainda não publicou o estado da interface.";
    bool buscaGlobalDisponivel;
    string? contextoDaBuscaAberta;

    void RegistrarAcoesDoCorreio()
    {
        for (int i = 0; i < AcoesCorreio.Length; i++)
        {
            int indice = i;
            manipuladores["correio." + AcoesCorreio[indice]] = () =>
            {
                ExecutarAcaoDoCorreio(indice);
                return Task.CompletedTask;
            };
        }
        // 2026-12-11 (uma barra só): o Pesquisar da faixa abre o campo de busca do cabeçalho.
        manipuladores[ComandosApp.CorreioPesquisar] = () =>
        {
            AbrirBuscaDoCorreio();
            return Task.CompletedTask;
        };
        LimparEstadoDoCorreio();
    }

    static bool PodeAbrirPainelDoCorreio(string id) =>
        id is ComandosApp.CorreioPesquisar or ComandosApp.CorreioNovo or ComandosApp.CorreioAtualizar;

    bool PrepararComandoCorreio(string id)
    {
        if (fechada || encerrandoCorreio || moduloAtual != Modulo.Correio) return false;
        if (!LerEstadoDoCorreio())
        {
            AvisarIndisponivel(id);
            return false;
        }
        // A pesquisa geral pode mudar de módulo e executar um comando antes do próximo
        // tique do Thunderbird. Operações sobre uma mensagem exigem a seleção já visível.
        if (PodeAbrirPainelDoCorreio(id) && !exibindoCorreio && janelaCorreio != 0 && interfaceCorreioPronta)
        {
            AreaDeLeituraCorreio.UpdateLayout();
            AjustarGeometriaCorreio();
        }
        if (exibindoCorreio && janelaCorreio != 0 && interfaceCorreioPronta && Faixa.Habilitado(id)) return true;
        AvisarIndisponivel(id);
        return false;
    }

    void ExecutarAcaoDoCorreio(int indice)
    {
        var id = "correio." + AcoesCorreio[indice];
        if (PrepararComandoCorreio(id) && acoesCorreioDisponiveis[indice]) SelecionarDestinoCorreio(6 + indice);
    }

    void AtualizarBuscaDoCorreio(bool disponivel)
    {
        buscaGlobalDisponivel = disponivel && contextoDoCorreio.Length > 0 &&
            categoriaDoCorreio is "mail-list" or "account" or "message" or "search";
        if (contextoDaBuscaAberta != null && (!buscaGlobalDisponivel || contextoDaBuscaAberta != contextoDoCorreio))
            FecharBuscaDoCorreio();
        Faixa.Habilitar(ComandosApp.CorreioPesquisar, buscaGlobalDisponivel);
    }

    void AbrirBuscaDoCorreio()
    {
        if (!PrepararComandoCorreio(ComandosApp.CorreioPesquisar) || !buscaGlobalDisponivel)
        {
            FecharBuscaDoCorreio();
            return;
        }
        MostrarCampoDeBuscaDoCorreio();
    }

    void MostrarCampoDeBuscaDoCorreio()
    {
        contextoDaBuscaAberta = contextoDoCorreio;
        PesquisaCorreio.Visibility = Visibility.Visible;
        AjustarBuscaDoCorreio(Faixa.ActualWidth);
        Movimento.Faixa(PesquisaCorreio);
        TermoDeBuscaCorreio.Focus(FocusState.Programmatic);
    }

    void FecharBuscaDoCorreio()
    {
        contextoDaBuscaAberta = null;
        TermoDeBuscaCorreio.Text = "";
        PesquisaCorreio.Visibility = Visibility.Collapsed;
    }

    async void AoTeclarBuscaDoCorreio(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            FecharBuscaDoCorreio();
            return;
        }
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        string termo = TermoDeBuscaCorreio.Text;
        if (contextoDaBuscaAberta is not { } contexto || string.IsNullOrWhiteSpace(termo)) return;
        contextoDaBuscaAberta = null;
        FecharBuscaDoCorreio();
        await EnviarAcaoDoCorreioAsync("global-search", contexto, termo);
    }

    void AoRedimensionarCabecalhoCorreio(object sender, SizeChangedEventArgs e)
    {
        if (PesquisaCorreio?.Visibility == Visibility.Visible) AjustarBuscaDoCorreio(e.NewSize.Width);
    }

    void AjustarBuscaDoCorreio(double largura)
    {
        // A própria faixa quebra a linha das ações quando não há espaço para título e abas.
        PesquisaCorreio.Width = Math.Max(0, Math.Min(largura - 24, Math.Clamp(largura * .42, 240, 400)));
    }

    void ReiniciarEstadoDoCorreio()
    {
        LimparEstadoDoCorreio();
        // O arquivo existente pode corresponder a outra execução e seleção de mensagens.
        try { ultimaGravacaoEstadoCorreio = File.GetLastWriteTimeUtc(CaminhoEstadoCorreio); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // O selo de não lidas também não vale de uma execução para outra.
        carimboSeloDoCorreio = ultimaGravacaoEstadoCorreio;
        DefinirSeloDoCorreio(null);
    }

    // ---------- selo de não lidas no trilho (2026-12-04) ----------

    DateTime carimboSeloDoCorreio, leuSeloDoCorreioEm;
    bool lendoSeloDoCorreio;

    /// <summary>O campo <c>unread</c> do estado publicado pela extensão: a soma das não lidas das caixas de entrada. Ausente (extensão
    /// antiga) ou <c>null</c> (a extensão não conseguiu contar): sem selo.</summary>
    static int? NaoLidasDoCorreio(JsonElement dados) =>
        dados.ValueKind == JsonValueKind.Object && dados.TryGetProperty("unread", out var u) && u.ValueKind == JsonValueKind.Number
        && u.TryGetInt32(out var n) && n >= 0 ? n : null;

    void DefinirSeloDoCorreio(int? naoLidas) =>
        TrilhoModulos.DefinirSelo(Modulo.Correio, naoLidas, naoLidas is { } n ? SeloDePendentes.NaoLidas(n) : null);

    /// <summary>Fora do módulo E-mail (o relógio do correio bate a cada 400 ms só para esconder a janela): lê do arquivo de estado só o
    /// campo <c>unread</c>, no máximo a cada 5 s, fora da thread da interface e só se o arquivo mudou. Não toca no resto do estado nem na
    /// faixa (a leitura completa é do <see cref="LerEstadoDoCorreio"/>, ao voltar ao módulo).</summary>
    async Task LerNaoLidasDoCorreioAsync()
    {
        if (fechada || lendoSeloDoCorreio || DateTime.UtcNow - leuSeloDoCorreioEm < TimeSpan.FromSeconds(5)) return;
        leuSeloDoCorreioEm = DateTime.UtcNow;
        lendoSeloDoCorreio = true;
        try
        {
            var visto = carimboSeloDoCorreio;
            var (mudou, carimbo, naoLidas) = await Task.Run(() =>
            {
                try
                {
                    var arquivo = new FileInfo(CaminhoEstadoCorreio);
                    if (!arquivo.Exists) return (visto != default, default(DateTime), (int?)null);
                    if (arquivo.LastWriteTimeUtc == visto) return (false, visto, null);
                    using var fluxo = new FileStream(arquivo.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var doc = JsonDocument.Parse(fluxo);
                    return (true, arquivo.LastWriteTimeUtc, NaoLidasDoCorreio(doc.RootElement));
                }
                // Arquivo no meio de uma gravação: a próxima leitura tenta de novo.
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return (false, visto, (int?)null); }
            });
            if (fechada || !mudou || moduloAtual == Modulo.Correio || processoCorreio is null) return;
            carimboSeloDoCorreio = carimbo;
            DefinirSeloDoCorreio(naoLidas);
        }
        finally { lendoSeloDoCorreio = false; }
    }

    void LimparEstadoDoCorreio()
    {
        interfaceCorreioPronta = false;
        leituraCorreioIncompleta = false;
        contextoDoCorreio = "";
        categoriaDoCorreio = "";
        acoesDoContexto = [];
        faixaContextual = null;
        if (Faixa.Definicao?.Modulo == Modulo.Correio && moduloAtual == Modulo.Correio)
            Faixa.AtualizarAbasDoCorreio(Faixas.Para(Modulo.Correio));
        ultimaGravacaoEstadoCorreio = default;
        AtualizarBuscaDoCorreio(false);
        AtualizarCabecalhoDoCorreio("E-mail", "Consulte mensagens, contatos e compromissos.");
        for (int i = 0; i < AcoesCorreio.Length; i++) HabilitarAcaoDoCorreio(i, false);
    }

    void HabilitarAcaoDoCorreio(int indice, bool habilitar)
    {
        acoesCorreioDisponiveis[indice] = habilitar;
        // Novo e-mail (primário) e Atualizar também são comandos da faixa desde 2026-12-11.
        Faixa.Habilitar("correio." + AcoesCorreio[indice], habilitar);
    }

    void AtualizarCabecalhoDoCorreio(string titulo, string resumo)
    {
        TituloPastaCorreio.Text = titulo;
        // O título fica numa linha só (reticências): a dica mostra o assunto ou o nome da pasta por inteiro.
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(TituloPastaCorreio, titulo);
        ResumoPastaCorreio.Text = resumo;
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(ResumoPastaCorreio, resumo.Length > 0 ? resumo : null);
        ResumoPastaCorreio.Visibility = resumo.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // Um erro breve na troca do arquivo não precisa apagar o painel já desenhado.
    // Comandos, porém, só podem agir sobre uma leitura válida da sessão atual.
    bool LerEstadoDoCorreio()
    {
        if (!UsandoCorreio) return false;
        bool FalhouLeitura()
        {
            if (interfaceCorreioPronta && exibindoCorreio && !leituraCorreioIncompleta)
                leituraCorreioIncompleta = true;
            else if (interfaceCorreioPronta) LimparEstadoDoCorreio();
            return false;
        }
        try
        {
            var arquivo = new FileInfo(CaminhoEstadoCorreio);
            if (!arquivo.Exists || inicioSessaoCorreio == default || arquivo.LastWriteTimeUtc < inicioSessaoCorreio)
            {
                motivoEsperaCorreio = arquivo.Exists ? "A extensão só publicou o estado de uma sessão anterior."
                    : "A extensão não publicou o estado da interface.";
                if (!arquivo.Exists) return FalhouLeitura();
                if (interfaceCorreioPronta) LimparEstadoDoCorreio();
                return false;
            }
            if (!leituraCorreioIncompleta && interfaceCorreioPronta &&
                (PreferenciasCorreio ? !aguardandoPreferencias : arquivo.LastWriteTimeUtc == ultimaGravacaoEstadoCorreio))
                return true;
            if (!interfaceCorreioPronta && arquivo.LastWriteTimeUtc == ultimaGravacaoEstadoCorreio) return false;
            using var fluxo = new FileStream(arquivo.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fluxo);
            var dados = doc.RootElement;
            // Só o complemento da sessão incorporada publica este contexto. A primeira conta pode ter a barra vazia.
            if (dados.ValueKind != JsonValueKind.Object ||
                !dados.TryGetProperty("version", out var versao) || versao.ValueKind != JsonValueKind.Number ||
                !versao.TryGetInt32(out int numero) || numero != 1 ||
                !dados.TryGetProperty("commands", out var comandos) || comandos.ValueKind != JsonValueKind.Object ||
                !dados.TryGetProperty("context", out var contexto) || contexto.ValueKind != JsonValueKind.Object ||
                TextoEstado(contexto, "kind").Length == 0 || TextoEstado(contexto, "token").Length == 0 ||
                !dados.TryGetProperty("toolbar", out var barra) || barra.ValueKind != JsonValueKind.Array)
            {
                motivoEsperaCorreio = "A extensão respondeu sem a barra de comandos esperada. Atualize o kit PMVNI.";
                return FalhouLeitura();
            }
            leituraCorreioIncompleta = false;
            if (PreferenciasCorreio)
            {
                interfaceCorreioPronta = true;
                aguardandoPreferencias = TextoEstado(contexto, "kind") != "settings";
                return true;
            }
            string titulo = TextoEstado(dados, "folder");
            if (EsperarEntrada(TextoEstado(contexto, "kind"), titulo)) return false;
            DefinirSeloDoCorreio(NaoLidasDoCorreio(dados));
            carimboSeloDoCorreio = arquivo.LastWriteTimeUtc;
            if (titulo.Length == 0 && dados.TryGetProperty("title", out var secao) &&
                secao.ValueKind == JsonValueKind.String) titulo = secao.GetString()?.Trim() ?? "";
            string resumo = dados.TryGetProperty("sender", out var remetente) && remetente.ValueKind == JsonValueKind.String ? remetente.GetString()?.Trim() ?? "" : "";
            if (dados.TryGetProperty("count", out var total) && total.ValueKind == JsonValueKind.Number &&
                total.TryGetInt32(out int quantidade) && quantidade >= 0)
            {
                var formato = CultureInfo.GetCultureInfo("pt-BR");
                resumo = quantidade == 1 ? "1 mensagem" : quantidade.ToString("N0", formato) + " mensagens";
            }
            for (int i = 0; i < AcoesCorreio.Length; i++)
                HabilitarAcaoDoCorreio(i, comandos.TryGetProperty(AcoesCorreio[i], out var ativo) && ativo.ValueKind == JsonValueKind.True);
            LerFaixaContextual(dados);
            if (categoriaDoCorreio == "calendar" && titulo == "Calendário") titulo = Faixas.NomeAgendaCorreio;
            AtualizarCabecalhoDoCorreio(titulo.Length == 0 ? "E-mail" : titulo, resumo);
            AtualizarBuscaDoCorreio(Verdadeiro(comandos, "globalSearch"));
            ultimaGravacaoEstadoCorreio = arquivo.LastWriteTimeUtc;
            interfaceCorreioPronta = true;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            motivoEsperaCorreio = ex is JsonException ? "O estado da interface veio incompleto."
                : "O Windows não permitiu ler o estado da interface.";
            return FalhouLeitura();
        }
    }
}
