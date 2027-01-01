using System.Text.Json;

namespace Pmvni.App;

// Dados transitórios de uma chegada. Não vão para as preferências, logs ou argumentos da notificação.
internal sealed record ChegadaWhatsApp(string Id, string Nome, string Texto, string? Foto)
{
    internal bool Silenciada { get; private init; }
    internal bool ApenasFoto { get; private init; }
    internal bool SemPrevia { get; private init; }
    internal bool Pronta => Id.Length == 0 && !Silenciada;

    internal static ChegadaWhatsApp Criar(string id, string? nome, string? mensagem, string? foto, bool previa)
    {
        if (!previa) return new(id, "", "", null) { SemPrevia = true };
        var titulo = AvisoDoSistema.Limpar(nome, 60);
        var texto = AvisoDoSistema.Limpar(mensagem, 150);
        if (AvisoDoSistema.Generico(texto) || texto == titulo) texto = "";
        if (AvisoDoSistema.Generico(titulo)) titulo = "";
        // O módulo do Windows também valida formato, dimensões e conteúdo do PNG antes de exibi-lo.
        var local = foto is { Length: <= 32768 } && foto.StartsWith("data:image/png;base64,", StringComparison.Ordinal);
        return new(id, titulo, texto, local ? foto : null);
    }

    internal static ChegadaWhatsApp? DaPagina(string json, bool previa)
    {
        if (json.Length is 0 or > 49152 || json[0] != '{') return null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
            var raiz = doc.RootElement;
            string? Ler(string chave) => raiz.TryGetProperty(chave, out var valor) && valor.ValueKind == JsonValueKind.String
                ? valor.GetString() : null;
            var tipo = Ler("tipo");
            if (tipo == "pmvni-whatsapp-pronto") return new("", "", "", null);
            if (tipo == "pmvni-whatsapp-silenciado") return new("", "", "", null) { Silenciada = true };
            if (Ler("id") is not { Length: > 0 and <= 128 } id ||
                string.IsNullOrWhiteSpace(id)) return null;
            if (tipo == "pmvni-whatsapp-foto")
            {
                if (!previa || FotoAvisoWhatsApp.Decodificar(Ler("foto")) is null) return null;
                return new(id, "", "", Ler("foto")) { ApenasFoto = true };
            }
            if (tipo != "pmvni-whatsapp-aviso") return null;
            return previa ? Criar(id, Ler("nome"), Ler("mensagem"), Ler("foto"), true) : Criar(id, null, null, null, false);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }
}

internal enum AcaoAvisoWhatsApp { Novo, Repetido, Vincular, Completar }

// O WhatsApp pode atualizar a lista antes ou depois de chamar Notification().
// Relacione as duas origens uma única vez, em ordem de chegada, mesmo com duas mensagens iguais.
internal sealed class AvisosWhatsApp
{
    sealed record Marca(long Quando, bool Nativo, string Id, int? Nome, int? Texto, bool SemPrevia)
    {
        internal string? Par { get; set; }
        internal bool Foto { get; set; }
        internal string? IdPagina { get; set; }
        internal string? IdConsulta { get; set; }
        internal bool Combina(Marca outra) =>
            !SemPrevia && !outra.SemPrevia &&
            (Nome != null || Texto != null || outra.Nome != null || outra.Texto != null) &&
            (Nome is null || outra.Nome is null || Nome == outra.Nome) &&
            (Texto is null || outra.Texto is null || Texto == outra.Texto);
    }

    readonly List<Marca> ultimas = [];
    internal void Reiniciar() => ultimas.Clear();

    // Não exponha à página a tag do aviso nativo nem a chave que ativa a janela.
    internal string? PedirFoto()
    {
        if (ultimas.LastOrDefault() is not { Foto: false, SemPrevia: false } aviso) return null;
        return aviso.IdConsulta = Guid.NewGuid().ToString("N");
    }

    internal bool AceitarFoto(string id, long agora)
    {
        if (ultimas.LastOrDefault() is not { Foto: false, SemPrevia: false } aviso || agora - aviso.Quando >= 5000 ||
            (id != aviso.IdPagina && id != aviso.IdConsulta)) return false;
        aviso.Foto = true;
        return true;
    }

    internal AcaoAvisoWhatsApp Receber(ChegadaWhatsApp aviso, bool nativo, long agora)
    {
        static int? Chave(string s) => s.Length > 0 ? StringComparer.OrdinalIgnoreCase.GetHashCode(s) : null;
        var atual = new Marca(agora, nativo, aviso.Id, Chave(aviso.Nome), Chave(aviso.Texto), aviso.SemPrevia)
            { Foto = aviso.Foto != null, IdPagina = nativo ? null : aviso.Id };
        ultimas.RemoveAll(m => agora - m.Quando >= 5000);
        if (ultimas.Any(m => m.Id == atual.Id || m.Par == atual.Id)) return AcaoAvisoWhatsApp.Repetido;

        var anterior = ultimas.Find(m => m.Nativo != nativo && m.Par is null && agora - m.Quando < 2500 && m.Combina(atual));
        if (anterior == null)
        {
            if (ultimas.Count == 64) ultimas.RemoveAt(0);
            ultimas.Add(atual);
            return AcaoAvisoWhatsApp.Novo;
        }
        anterior.Par = atual.Id;
        if (!ReferenceEquals(anterior, ultimas[^1])) return AcaoAvisoWhatsApp.Repetido;
        if (!nativo) anterior.IdPagina = aviso.Id;
        bool maisDetalhes = atual.Nome != null && anterior.Nome == null || atual.Texto != null && anterior.Texto == null ||
            atual.Foto && !anterior.Foto;
        if (maisDetalhes && (!anterior.Foto || atual.Foto) && (anterior.Nome == null || atual.Nome != null) &&
            (anterior.Texto == null || atual.Texto != null))
        {
            anterior.Foto = atual.Foto;
            return AcaoAvisoWhatsApp.Completar;
        }
        // Só atribua o clique ao evento nativo se for a mesma conversa.
        return nativo && atual.Nome != null && atual.Nome == anterior.Nome ? AcaoAvisoWhatsApp.Vincular : AcaoAvisoWhatsApp.Repetido;
    }
}
