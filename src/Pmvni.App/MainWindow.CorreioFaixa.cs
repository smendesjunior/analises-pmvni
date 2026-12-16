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
                "home" => Faixas.NomePaginaInicial,
                "file" => "Arquivo",
                "view" => "Exibir",
                "" => grupo is "Arquivo" or "Exibir" ? grupo : Faixas.NomePaginaInicial,
                var outra => outra
            };
            bool menu = Verdadeiro(item, "menu");
            string rotulo = GlifosDoCorreio.Rotulo(id, nome);
            var comando = new ComandoFaixa(PrefixoAcaoContextual + id, menu ? rotulo + " ▾" : rotulo,
                GlifosDoCorreio.Para(id, nome), Verdadeiro(item, "toggle") ? TipoComando.Alternar : TipoComando.Botao,
                Descricao: nome, Grupo: grupo.Length > 0 ? grupo : null);
            lista.Add(new(id, comando, aba, Verdadeiro(item, "enabled"), Verdadeiro(item, "checked")));
        }

        var novas = lista.ToArray();
        bool novaEstrutura = faixaContextual == null || !acoesDoContexto.Select(a => (a.Aba, a.Botao))
            .SequenceEqual(novas.Select(a => (a.Aba, a.Botao)));
        bool mudouCategoria = tipo != categoriaDoCorreio;
        categoriaDoCorreio = tipo;
        contextoDoCorreio = token;
        acoesDoContexto = novas;
        if (novaEstrutura || mudouCategoria)
        {
            var abas = novas.GroupBy(a => a.Aba).Select(aba => new AbaFaixa(aba.Key,
                aba.GroupBy(a => a.Botao.Grupo).SelectMany(grupo => grupo.Select(a => a.Botao)).ToArray()));
            faixaContextual = Faixas.ParaCorreioContextual(abas, tipo);
            SincronizarFaixaContextual();
        }
        // Selecionar outra mensagem ou pasta muda o token. A aba inicial é selecionada quando a categoria da página muda.
        if (mudouCategoria) SelecionarAbaInicialDe(Modulo.Correio);
        foreach (var acao in novas)
        {
            if (Faixa.Habilitado(acao.Botao.Id) != acao.Habilitada) Faixa.Habilitar(acao.Botao.Id, acao.Habilitada);
            if (acao.Botao.Tipo == TipoComando.Alternar && Faixa.Ligado(acao.Botao.Id) != acao.Marcada)
                Faixa.Ligar(acao.Botao.Id, acao.Marcada);
        }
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
        // Enquanto o Thunderbird lê ou apaga o arquivo no Windows (STATUS_DELETE_PENDING),
        // o pedido ainda está em processamento: aguarde o próximo ciclo sem falhar a busca.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return true; }
    }

    Task PedirAcaoContextualAsync(string id)
    {
        // O clique já inverteu o botão. Só a confirmação da extensão deve mudar a marca.
        if (acoesDoContexto.FirstOrDefault(a => a.Id == id) is { Botao.Tipo: TipoComando.Alternar } acao)
            Faixa.Ligar(acao.Botao.Id, acao.Marcada);
        return EnviarAcaoDoCorreioAsync(id, contextoDoCorreio);
    }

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
            if (File.Exists(CaminhoAcaoCorreio)) throw new IOException("O e-mail ainda está processando o comando anterior.");
            if (!LerEstadoDoCorreio() || contextoDoCorreio != contexto || moduloAtual != Modulo.Correio || !exibindoCorreio || janelaCorreio == 0 ||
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
                    throw new IOException("A janela do e-mail foi fechada antes de receber o comando.");
                CorreioWin.PostMessage(janelaCorreio, 0x101, 0x7b, unchecked((int)0xc0000001));
                if (termo != null)
                {
                    // O complemento retira o arquivo antes de pesquisar. Se encerrar durante o envio,
                    // remova o termo pendente enquanto esta solicitação ainda possui a fila de comandos.
                    for (int i = 0; i < 50 && PedidoDoCorreioPendente(nonce); i++) await Task.Delay(100);
                    if (PedidoDoCorreioPendente(nonce)) throw new IOException("O e-mail não recebeu a pesquisa. Tente novamente.");
                }
                publicado = false;
            }
            finally
            {
                try { File.Delete(temporario); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                try { if (publicado && PedidoDoCorreioPendente(nonce)) File.Delete(CaminhoAcaoCorreio); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }));
    }
}
