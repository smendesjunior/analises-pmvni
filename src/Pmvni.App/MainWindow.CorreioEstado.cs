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
        LimparEstadoDoCorreio();
    }

    void ExecutarAcaoDoCorreio(int indice)
    {
        if (moduloAtual != Modulo.Correio || janelaCorreio == 0 || !exibindoCorreio) return;
        LerEstadoDoCorreio();
        if (acoesCorreioDisponiveis[indice]) SelecionarDestinoCorreio(6 + indice);
    }

    void AoCriarCorreio(object sender, RoutedEventArgs e) => ExecutarAcaoDoCorreio(0);
    void AoAtualizarCorreio(object sender, RoutedEventArgs e) => ExecutarAcaoDoCorreio(1);

    void AtualizarBuscaDoCorreio(bool disponivel)
    {
        buscaGlobalDisponivel = disponivel && contextoDoCorreio.Length > 0 &&
            categoriaDoCorreio is "mail-list" or "account" or "message" or "search";
        if (contextoDaBuscaAberta != null && (!buscaGlobalDisponivel || contextoDaBuscaAberta != contextoDoCorreio))
            FecharBuscaDoCorreio();
        BotaoBuscarCorreio.Visibility = buscaGlobalDisponivel && contextoDaBuscaAberta == null ? Visibility.Visible : Visibility.Collapsed;
    }

    void AoAbrirBuscaDoCorreio(object sender, RoutedEventArgs e)
    {
        LerEstadoDoCorreio();
        if (!buscaGlobalDisponivel || moduloAtual != Modulo.Correio || !exibindoCorreio)
        {
            FecharBuscaDoCorreio();
            return;
        }
        contextoDaBuscaAberta = contextoDoCorreio;
        BotaoBuscarCorreio.Visibility = Visibility.Collapsed;
        TermoDeBuscaCorreio.Visibility = Visibility.Visible;
        TermoDeBuscaCorreio.Focus(FocusState.Programmatic);
    }

    void FecharBuscaDoCorreio()
    {
        contextoDaBuscaAberta = null;
        TermoDeBuscaCorreio.Text = "";
        TermoDeBuscaCorreio.Visibility = Visibility.Collapsed;
        BotaoBuscarCorreio.Visibility = buscaGlobalDisponivel ? Visibility.Visible : Visibility.Collapsed;
    }

    async void AoTeclarBuscaDoCorreio(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            FecharBuscaDoCorreio();
            BotaoBuscarCorreio.Focus(FocusState.Keyboard);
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
        if (RotuloNovoCorreio is null || RotuloAtualizarCorreio is null || RotuloBuscarCorreio is null) return;
        TermoDeBuscaCorreio.Width = Math.Clamp(e.NewSize.Width - 270, 80, 320);
        var visibilidade = e.NewSize.Width < 560 ? Visibility.Collapsed : Visibility.Visible;
        RotuloBuscarCorreio.Visibility = visibilidade;
        RotuloAtualizarCorreio.Visibility = visibilidade;
        RotuloNovoCorreio.Visibility = visibilidade;
    }

    void ReiniciarEstadoDoCorreio()
    {
        LimparEstadoDoCorreio();
        // O arquivo existente pode corresponder a outra execução e seleção de mensagens.
        try { ultimaGravacaoEstadoCorreio = File.GetLastWriteTimeUtc(CaminhoEstadoCorreio); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    void LimparEstadoDoCorreio()
    {
        contextoDoCorreio = "";
        categoriaDoCorreio = "";
        acoesDoContexto = [];
        faixaContextual = null;
        if (Faixa.Definicao?.Modulo == Modulo.Correio && moduloAtual == Modulo.Correio)
            Faixa.AtualizarAbasDoCorreio(Faixas.Para(Modulo.Correio));
        ultimaGravacaoEstadoCorreio = default;
        AjustarAcoesDoCabecalho("account");
        AtualizarBuscaDoCorreio(false);
        AtualizarCabecalhoDoCorreio("E-mail", "Consulte mensagens, contatos e compromissos.");
        for (int i = 0; i < AcoesCorreio.Length; i++) HabilitarAcaoDoCorreio(i, false);
    }

    void HabilitarAcaoDoCorreio(int indice, bool habilitar)
    {
        acoesCorreioDisponiveis[indice] = habilitar;
        if (indice == 0) BotaoNovoCorreio.IsEnabled = habilitar;
        else if (indice == 1) BotaoAtualizarCorreio.IsEnabled = habilitar;
        else Faixa.Habilitar("correio." + AcoesCorreio[indice], habilitar);
    }

    void AtualizarCabecalhoDoCorreio(string titulo, string resumo)
    {
        TituloPastaCorreio.Text = titulo;
        // O título fica numa linha só (reticências): a dica mostra o assunto ou o nome da pasta por inteiro.
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(TituloPastaCorreio, titulo);
        ResumoPastaCorreio.Text = resumo;
        ResumoPastaCorreio.Visibility = resumo.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void LerEstadoDoCorreio()
    {
        if (moduloAtual != Modulo.Correio) return;
        try
        {
            var arquivo = new FileInfo(CaminhoEstadoCorreio);
            if (!arquivo.Exists)
            {
                if (ultimaGravacaoEstadoCorreio != default) LimparEstadoDoCorreio();
                return;
            }
            if (arquivo.LastWriteTimeUtc == ultimaGravacaoEstadoCorreio) return;
            using var fluxo = new FileStream(arquivo.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fluxo);
            var dados = doc.RootElement;
            if (dados.ValueKind != JsonValueKind.Object ||
                !dados.TryGetProperty("version", out var versao) || versao.ValueKind != JsonValueKind.Number ||
                !versao.TryGetInt32(out int numero) || numero != 1 ||
                !dados.TryGetProperty("commands", out var comandos) || comandos.ValueKind != JsonValueKind.Object)
            {
                LimparEstadoDoCorreio();
                return;
            }
            string titulo = dados.TryGetProperty("folder", out var pasta) && pasta.ValueKind == JsonValueKind.String
                ? pasta.GetString()?.Trim() ?? "" : "";
            if (titulo.Length == 0 && dados.TryGetProperty("title", out var secao) &&
                secao.ValueKind == JsonValueKind.String) titulo = secao.GetString()?.Trim() ?? "";
            string resumo = dados.TryGetProperty("sender", out var remetente) && remetente.ValueKind == JsonValueKind.String ? remetente.GetString()?.Trim() ?? "" : "";
            if (dados.TryGetProperty("count", out var total) && total.ValueKind == JsonValueKind.Number &&
                total.TryGetInt32(out int quantidade) && quantidade >= 0)
            {
                var formato = CultureInfo.GetCultureInfo("pt-BR");
                resumo = quantidade == 1 ? "1 mensagem" : quantidade.ToString("N0", formato) + " mensagens";
            }
            AtualizarCabecalhoDoCorreio(titulo.Length == 0 ? "E-mail" : titulo, resumo);
            for (int i = 0; i < AcoesCorreio.Length; i++)
                HabilitarAcaoDoCorreio(i, comandos.TryGetProperty(AcoesCorreio[i], out var ativo) && ativo.ValueKind == JsonValueKind.True);
            LerFaixaContextual(dados);
            AtualizarBuscaDoCorreio(Verdadeiro(comandos, "globalSearch"));
            ultimaGravacaoEstadoCorreio = arquivo.LastWriteTimeUtc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LimparEstadoDoCorreio();
        }
    }
}
