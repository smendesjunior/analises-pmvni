using System.Text.Json;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    const string PrefixoAcaoContextual = "correio.ui.";
    static string CaminhoAcaoCorreio => Path.Combine(Path.GetDirectoryName(CaminhoEstadoCorreio)!, "pmvni-ui-action.json");
    sealed record AcaoDaJanela(string Id, ComandoFaixa Botao, string Aba, bool Habilitada, bool Marcada);

    string contextoDoCorreio = "";
    string categoriaDoCorreio = "";
    AcaoDaJanela[] acoesDoContexto = [];
    DefinicaoFaixa? faixaContextual;

    static string TextoEstado(JsonElement objeto, string nome) =>
        objeto.TryGetProperty(nome, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString()?.Trim() ?? "" : "";

    static bool Verdadeiro(JsonElement objeto, string nome) =>
        objeto.TryGetProperty(nome, out var valor) && valor.ValueKind == JsonValueKind.True;

    static string GlifoContextual(string id, string rotulo)
    {
        var chave = id.ToLowerInvariant();
        var nome = rotulo.ToLowerInvariant();
        if (chave.Contains("replyall") || nome.StartsWith("responder a todos")) return Glifos.ResponderATodos;
        if (nome.StartsWith("mais") || chave.EndsWith("more")) return Glifos.MaisOpcoes;
        if (nome.StartsWith("mover")) return Glifos.AbrirPasta;
        if (nome.StartsWith("copiar")) return Glifos.Copiar;
        if (nome.StartsWith("categorizar") || nome.StartsWith("etiqueta")) return Glifos.Etiqueta;
        if (nome.StartsWith("marcar") || nome.StartsWith("ler mensagens")) return Glifos.Despacho;
        if (nome.StartsWith("spam") || nome.StartsWith("lixo eletr")) return Glifos.Alerta;
        if (nome.StartsWith("nova mensagem") || nome.StartsWith("escrever")) return Glifos.Editar;
        if (nome.Contains("pasta") && nome.StartsWith("opções")) return Glifos.AbrirPasta;
        if (nome.StartsWith("receber") || nome.StartsWith("atualizar")) return Glifos.Atualizar;
        if (nome.Contains("thunderai")) return Glifos.Ia;
        if (chave.Contains("reply") || chave.Contains("respond")) return Glifos.Responder;
        if (chave.Contains("forward") || chave.Contains("encaminh")) return Glifos.Avancar;
        if (chave.Contains("archiv") || chave.Contains("arquiv")) return Glifos.Arquivar;
        if (chave.Contains("delete") || chave.Contains("excluir")) return Glifos.Excluir;
        if (chave.Contains("print")) return Glifos.Imprimir;
        if (chave.Contains("save")) return Glifos.Salvar;
        if (chave.Contains("search") || chave.Contains("find")) return Glifos.Pesquisar;
        if (chave.Contains("attach")) return Glifos.Anexar;
        if (chave.Contains("contact") || chave.Contains("address")) return Glifos.Pessoas;
        if (chave.Contains("event") || chave.Contains("calendar")) return Glifos.Ano;
        if (chave.Contains("task")) return Glifos.Conferir;
        if (chave.Contains("setting") || chave.Contains("pref")) return Glifos.Engrenagem;
        if (chave.Contains("refresh") || chave.Contains("sync")) return Glifos.Atualizar;
        if (chave.Contains("tag")) return Glifos.Etiqueta;
        if (chave.Contains("filter")) return Glifos.Filtro;
        if (chave.Contains("star") || chave.Contains("flag")) return Glifos.Favoritar;
        if (chave.Contains("edit")) return Glifos.Editar;
        if (rotulo.StartsWith("Nov", StringComparison.OrdinalIgnoreCase)) return Glifos.Adicionar;
        return Glifos.Documento;
    }

    void LerFaixaContextual(JsonElement dados)
    {
        if (!dados.TryGetProperty("context", out var contexto) || contexto.ValueKind != JsonValueKind.Object ||
            !dados.TryGetProperty("toolbar", out var barra) || barra.ValueKind != JsonValueKind.Array)
        {
            // A versão anterior do complemento continua usando os quatro comandos nativos fixos.
            if (faixaContextual != null)
            {
                contextoDoCorreio = "";
                categoriaDoCorreio = "";
                acoesDoContexto = [];
                faixaContextual = null;
                Faixa.AtualizarAbasDoCorreio(Faixas.Para(Modulo.Correio));
            }
            return;
        }

        string token = TextoEstado(contexto, "token");
        string tipo = TextoEstado(contexto, "kind");
        // Comandos de mensagem permanecem no cabeçalho do correio; outras páginas só os exibem
        // quando o próprio Thunderbird informa que estão disponíveis naquela área.
        AjustarAcoesDoCabecalho(tipo);
        var lista = new List<AcaoDaJanela>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in barra.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string id = TextoEstado(item, "id");
            string nome = TextoEstado(item, "label");
            if (token.Length == 0 || id.Length == 0 || nome.Length == 0 || !vistos.Add(id)) continue;
            string grupo = TextoEstado(item, "group");
            string aba = TextoEstado(item, "tab") switch
            {
                "home" => "Página Inicial",
                "file" => "Arquivo",
                "view" => "Exibir",
                "" => grupo is "Arquivo" or "Exibir" ? grupo : "Página Inicial",
                var outra => outra
            };
            bool menu = Verdadeiro(item, "menu");
            var comando = new ComandoFaixa(PrefixoAcaoContextual + id, menu ? nome + " ▾" : nome,
                GlifoContextual(id, nome), Verdadeiro(item, "toggle") ? TipoComando.Alternar : TipoComando.Botao,
                Descricao: nome, Grupo: grupo.Length > 0 ? grupo : null);
            lista.Add(new(id, comando, aba, Verdadeiro(item, "enabled"), Verdadeiro(item, "checked")));
        }

        var novas = lista.ToArray();
        bool novaEstrutura = faixaContextual == null || !acoesDoContexto.Select(a => (a.Aba, a.Botao))
            .SequenceEqual(novas.Select(a => (a.Aba, a.Botao)));
        bool mudouCategoria = tipo != categoriaDoCorreio;
        bool tinhaInicio = faixaContextual?.Abas.Any(a => a.Nome == "Página Inicial") == true;
        categoriaDoCorreio = tipo;
        contextoDoCorreio = token;
        acoesDoContexto = novas;
        if (novaEstrutura)
        {
            var modelo = Faixas.Para(Modulo.Correio);
            var abas = new List<AbaFaixa>();
            var porAba = novas.GroupBy(a => a.Aba).OrderBy(a => a.Key switch
                { "Página Inicial" => 0, "Arquivo" => 1, "Exibir" => 2, _ => 3 });
            foreach (var aba in porAba)
            {
                var botoes = aba.GroupBy(a => a.Botao.Grupo).SelectMany(grupo => grupo.Select(a => a.Botao)).ToArray();
                abas.Add(new(aba.Key, botoes));
            }
            abas.AddRange(modelo.Abas.Where(a => a.Nome is "Navegação" or "Ajuda"));
            faixaContextual = modelo with { Abas = abas, AbaPadrao = 0 };
            SincronizarFaixaContextual();
        }
        // Uma seleção ou troca de pasta também muda o token. Só a categoria de página
        // (ou a chegada da primeira faixa útil) determina a aba que abre por padrão.
        if ((mudouCategoria || !tinhaInicio) && faixaContextual?.Abas.Any(a => a.Nome == "Página Inicial") == true)
            Faixa.EscolherAba("Página Inicial");
        foreach (var acao in novas)
        {
            if (Faixa.Habilitado(acao.Botao.Id) != acao.Habilitada) Faixa.Habilitar(acao.Botao.Id, acao.Habilitada);
            if (acao.Botao.Tipo == TipoComando.Alternar && Faixa.Ligado(acao.Botao.Id) != acao.Marcada)
                Faixa.Ligar(acao.Botao.Id, acao.Marcada);
        }
    }

    void AjustarAcoesDoCabecalho(string tipo)
    {
        bool correio = tipo is "mail-list" or "message" or "account";
        BotaoNovoCorreio.Visibility = correio || acoesCorreioDisponiveis[0] ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        BotaoAtualizarCorreio.Visibility = correio || acoesCorreioDisponiveis[1] ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    void SincronizarFaixaContextual()
    {
        if (faixaContextual != null) Faixa.AtualizarAbasDoCorreio(faixaContextual);
    }

    static bool PedidoDoCorreioPendente(string nonce)
    {
        try
        {
            using var fluxo = new FileStream(CaminhoAcaoCorreio, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fluxo);
            return TextoEstado(doc.RootElement, "nonce") == nonce;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    Task PedirAcaoContextualAsync(string id) => EnviarAcaoDoCorreioAsync(id, contextoDoCorreio);

    Task EnviarAcaoDoCorreioAsync(string id, string contexto, string? termo = null)
    {
        var caixa = termo == null ? Faixa.AncoraDoComando : null;
        var anchor = caixa is { } r ? new {
            left = (int)Math.Floor(r.Left), top = (int)Math.Floor(r.Top),
            right = (int)Math.Ceiling(r.Right), bottom = (int)Math.Ceiling(r.Bottom)
        } : null;
        return NaFilaAsync(() => TentarAsync(async () =>
        {
            if (contexto.Length == 0 || moduloAtual != Modulo.Correio || !exibindoCorreio) return;
            // Cada solicitação é retirada pela extensão antes de executar o comando.
            // Aguarda a retirada da anterior para não sobrescrever dois cliques rápidos.
            if (File.Exists(CaminhoAcaoCorreio) && File.GetLastWriteTimeUtc(CaminhoAcaoCorreio) < DateTime.UtcNow.AddSeconds(-10))
                File.Delete(CaminhoAcaoCorreio);
            for (int i = 0; i < 40 && File.Exists(CaminhoAcaoCorreio); i++) await Task.Delay(25);
            if (File.Exists(CaminhoAcaoCorreio)) throw new IOException("O correio ainda está processando o comando anterior.");
            LerEstadoDoCorreio();
            if (contextoDoCorreio != contexto || moduloAtual != Modulo.Correio || !exibindoCorreio || janelaCorreio == 0 ||
                !(termo == null ? acoesDoContexto.Any(a => a.Id == id && a.Habilitada) : buscaGlobalDisponivel)) return;
            string nonce = Guid.NewGuid().ToString("N");
            string temporario = CaminhoAcaoCorreio + "." + nonce + ".tmp";
            bool publicado = false;
            try
            {
                var pedido = termo == null ? JsonSerializer.SerializeToUtf8Bytes(new { context = contexto, id, nonce, anchor })
                    : JsonSerializer.SerializeToUtf8Bytes(new { context = contexto, id, nonce, query = termo });
                File.WriteAllBytes(temporario, pedido);
                File.Move(temporario, CaminhoAcaoCorreio);
                publicado = true;
                CorreioWin.SetForegroundWindow(janelaCorreio);
                if (!CorreioWin.PostMessage(janelaCorreio, 0x100, 0x7b, 1))
                    throw new IOException("A janela de correio foi fechada antes de receber o comando.");
                CorreioWin.PostMessage(janelaCorreio, 0x101, 0x7b, unchecked((int)0xc0000001));
                if (termo != null)
                {
                    // O complemento retira o arquivo antes de pesquisar. Se encerrar durante o envio,
                    // remova o termo pendente enquanto esta solicitação ainda possui a fila de comandos.
                    for (int i = 0; i < 50 && PedidoDoCorreioPendente(nonce); i++) await Task.Delay(100);
                    if (PedidoDoCorreioPendente(nonce)) throw new IOException("O correio não recebeu a busca. Tente novamente.");
                }
                publicado = false;
            }
            finally
            {
                File.Delete(temporario);
                if (publicado && PedidoDoCorreioPendente(nonce)) File.Delete(CaminhoAcaoCorreio);
            }
        }));
    }
}
