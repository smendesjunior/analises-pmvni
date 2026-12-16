using System.Text.Json;
using Pmvni.Agentes;

namespace Pmvni.App;

/// <summary>Uma escolha da página CAD ou PDF. O Antigravity inclui o esforço no próprio id do modelo.</summary>
internal sealed record ModeloPrancha(Provedor Fonte, string Id, string Esforco = "")
{
    internal const string Padrao = "chatgpt:" + ModeloIaAjuste.ModeloPadrao;
    internal string IdCli => Fonte == Provedor.Antigravity && Esforco != "" ? Id + "-" + Esforco : Id;
    internal string Chave => Provedores.Sufixo(Fonte) + ":" + IdCli + (Fonte != Provedor.Antigravity && Esforco != "" ? "#" + Esforco : "");
    internal string NomeModelo => (Fonte == Provedor.ChatGpt ? "Codex" : Provedores.Nome(Fonte)) + " · " + Id;
    internal string Nome => NomeModelo + (Esforco == "" ? "" : " · " + CatalogoIa.NomeNivel(Esforco));

    internal static ModeloPrancha Ler(string chave) => TentarLer(chave)
        ?? throw new InvalidOperationException("Selecione o modelo da página em Ajustes › Modelos da análise.");

    internal static ModeloPrancha? TentarLer(string? chave)
    {
        if (chave?.Split(':', 2) is not [var prefixo, var valor] || Provedores.DoSufixo(prefixo) is not { } fonte) return null;
        var partes = valor.Split('#', 2);
        var id = partes[0];
        if (!CatalogoIa.ModeloValido(id) || id.Any(char.IsControl)) return null;
        if (fonte == Provedor.Antigravity)
        {
            if (partes.Length > 1) return null;
            var hifen = id.LastIndexOf('-');
            return hifen > 0 && CatalogoIa.NivelValido(id[(hifen + 1)..])
                ? new(fonte, id[..hifen], id[(hifen + 1)..]) : new(fonte, id);
        }
        if (partes.Length == 1) return new(fonte, id);
        return AceitaNivel(fonte, partes[1]) ? new(fonte, id, partes[1]) : null;
    }

    static bool AceitaNivel(Provedor fonte, string nivel) => CatalogoIa.NivelValido(nivel)
        && (fonte != Provedor.Claude || nivel is not ("none" or "minimal" or "ultra"));

    internal static IEnumerable<string> DoAgy(string saida) => saida.Split('\n')
        .Where(l => l.Contains('\t')).Select(l => l.Split('\t')[0].Trim())
        .Where(CatalogoIa.ModeloValido).Distinct();

    // Uma linha por combinação que o CLI oferece. Os seletores agrupam pelo par (provedor, id).
    internal static IReadOnlyList<ModeloPrancha> Opcoes(IEnumerable<ModeloIa> codex, IEnumerable<ModeloIa> claude, IEnumerable<string> agy)
    {
        static IEnumerable<ModeloPrancha> ComNiveis(Provedor fonte, IEnumerable<ModeloIa> lista)
        {
            foreach (var m in lista.Where(m => CatalogoIa.ModeloValido(m.Id)))
            {
                yield return new(fonte, m.Id);
                foreach (var nivel in m.Niveis.Where(n => AceitaNivel(fonte, n)))
                    yield return new(fonte, m.Id, nivel);
            }
        }
        return ComNiveis(Provedor.ChatGpt, codex).Concat(ComNiveis(Provedor.Claude, claude))
            .Concat(agy.Select(id => TentarLer("antigravity:" + id)).OfType<ModeloPrancha>()).Distinct().ToList();
    }

    internal string Programa(Pecas p) => (Fonte switch {
        Provedor.ChatGpt => p.Codex, Provedor.Claude => p.Claude, _ => p.Antigravity
    }) is { Length: > 0 } programa ? programa
        : throw new InvalidOperationException(Nome + " indisponível. Confira a instalação ou altere Ajustes › Modelos da análise.");

    internal IReadOnlyList<string> Argumentos => Fonte == Provedor.Antigravity ? ["--model", IdCli]
        : EscolhaIa.Argumentos(Fonte == Provedor.ChatGpt ? FonteIa.Codex : FonteIa.ClaudeCode, new(Id, Esforco));

    internal static void AmbienteAntigravity(IDictionary<string, string?> env)
    {
        AmbienteFilho.Aplicar(env, Provedor.Antigravity, ModoAcesso.Conta, null);
        foreach (var chave in env.Keys.Where(k => k.StartsWith("GEMINI_", StringComparison.OrdinalIgnoreCase)
            || k.StartsWith("GOOGLE_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("VERTEX", StringComparison.OrdinalIgnoreCase)
            || k.StartsWith("CLOUDSDK_", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(chave);
    }

    /// <summary>O Claude recebe PNG em base64 na entrada padrão. Codex e Antigravity recebem só arquivos temporários dos recortes.</summary>
    internal (string Entrada, IaDespacho.OpcoesIa Opcoes) Preparar(string programa, string pedido,
        IReadOnlyList<string> anexos, IReadOnlyList<string> rotaCodex)
    {
        void Ambiente(IDictionary<string, string?> env)
        {
            if (Fonte == Provedor.Antigravity) AmbienteAntigravity(env);
            else AmbienteFilho.Aplicar(env, Fonte, ModoAcesso.Conta, null);
        }
        var op = new IaDespacho.OpcoesIa(SemArquivos: true, Limite: ModeloIaAjuste.Limite, Ambiente: Ambiente);
        if (Fonte == Provedor.ChatGpt)
            return (pedido, op with { ArgumentosCodex = [.. rotaCodex, .. Argumentos, .. anexos.SelectMany(a => new[] { "--image", a })] });
        if (Fonte == Provedor.Claude)
        {
            if (anexos.Count > 0)
            {
                var content = anexos.Select(data => (object)new { type = "image", source = new { type = "base64", media_type = "image/png", data } }).ToList();
                content.Add(new { type = "text", text = pedido });
                pedido = JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content } }) + "\n";
            }
            return (pedido, op with { ArgumentosClaude = [.. Argumentos, "--no-session-persistence"], ClaudeStreamJson = anexos.Count > 0 });
        }
        if (anexos.Count > 0)
            pedido = "Leia somente as imagens anexas pelo visualizador de arquivos. Se não puder vê-las, declare essa limitação.\n"
                + string.Join("\n", anexos.Select(a => "@" + Path.GetFileName(a))) + "\n" + pedido;
        pedido = JsonSerializer.Serialize(new { @event = "user", message = new { content = pedido } }) + "\n";
        // --mode plan gera um plano e pede confirmação em vez de responder à consulta.
        return (pedido, op with { SemArquivos = anexos.Count == 0, ComandoPontual = new(programa,
            [.. Argumentos, "--sandbox", "--disable-slash-commands", "--input-format", "stream-json", "--output-format", "stream-json", "-p="], null, false) });
    }

    internal async Task<string> ConsultarAsync(Pecas pecas, string pedido, IReadOnlyList<string> imagens, IReadOnlyList<string> rotaCodex, CancellationToken ct)
    {
        var programa = Programa(pecas);
        var arquivos = new List<string>();
        DirectoryInfo? pasta = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            if (imagens.Count > 0 && Fonte != Provedor.Claude)
            {
                pasta = Directory.CreateTempSubdirectory("pmvni-prancha-");
                foreach (var imagem in imagens)
                {
                    var caminho = Path.Combine(pasta.FullName, $"recorte-{arquivos.Count + 1}.png");
                    arquivos.Add(caminho);
                    await File.WriteAllBytesAsync(caminho, Convert.FromBase64String(imagem), ct).ConfigureAwait(false);
                }
            }
            var (entrada, opcoes) = Preparar(programa, pedido, Fonte == Provedor.Claude ? imagens : arquivos, rotaCodex);
            var texto = await IaDespacho.PerguntarAsync(Fonte == Provedor.Claude ? programa : null,
                Fonte == Provedor.ChatGpt ? programa : null, entrada, ct, pasta: pasta?.FullName, opcoes: opcoes).ConfigureAwait(false);
            if (Fonte == Provedor.Antigravity || opcoes.ClaudeStreamJson) texto = Resultado(texto);
            if (string.IsNullOrWhiteSpace(texto)) throw new InvalidOperationException("Resposta vazia de " + Nome);
            return texto.Trim();
        }
        finally
        {
            foreach (var arquivo in arquivos)
                try { File.Delete(arquivo); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            try { pasta?.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    internal string Resultado(string saida)
    {
        foreach (var linha in saida.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!linha.StartsWith('{')) continue;
            using var doc = JsonDocument.Parse(linha);
            var r = doc.RootElement;
            if (r.TryGetProperty("init", out var init) && init.TryGetProperty("model", out var id) && id.GetString() != IdCli)
                throw new InvalidOperationException("O Antigravity iniciou outro modelo. Confira Ajustes › Modelos da análise.");
            if (!r.TryGetProperty("result", out var resultado)) continue;
            if (Fonte == Provedor.Claude && resultado.ValueKind == JsonValueKind.String)
            {
                if (r.TryGetProperty("is_error", out var erro) && erro.ValueKind == JsonValueKind.True)
                    throw new InvalidOperationException(resultado.GetString());
                return resultado.GetString() ?? "";
            }
            if (Fonte == Provedor.Antigravity && resultado.ValueKind == JsonValueKind.Object)
            {
                if (resultado.TryGetProperty("error", out var motivo) && !string.IsNullOrWhiteSpace(motivo.GetString()))
                    throw new InvalidOperationException(motivo.GetString());
                if (resultado.TryGetProperty("status", out var estado) && estado.GetString() != "SUCCESS")
                    throw new InvalidOperationException("O Antigravity interrompeu a consulta.");
                if (resultado.TryGetProperty("response", out var resposta)) return resposta.GetString() ?? "";
            }
        }
        throw new InvalidOperationException("Sem resposta final de " + Nome);
    }
}
