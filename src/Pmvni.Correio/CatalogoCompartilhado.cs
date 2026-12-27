using System.Text;
using System.Text.Json;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio;

// A identificação local da conta nunca vai para o servidor. Os campos alterados
// ficam no cofre junto das preferências, inclusive durante uma queda de rede.
internal sealed record EdicaoEtiqueta(string ContaId, string Chave, Guid Id, CamposEtiqueta Campos);

[Flags]
internal enum CamposEtiqueta { Nome = 1, Cor = 2, Tipo = 4, Ordem = 8, Todos = 15 }

internal static class CatalogoCompartilhado
{
    sealed record Item(string Chave, string Nome, string Cor, TipoEtiqueta Tipo, int Ordem, Guid Id, CamposEtiqueta Campos);
    sealed record Registro(int Versao, Item[] Itens);
    const int Limite = 32 * 1024;

    public static Preferencias Editar(Preferencias opcoes, Etiqueta etiqueta, bool somenteCor = false)
    {
        var conta = etiqueta.ContaId;
        var comparar = opcoes.ComparadorEtiquetas(conta);
        bool Mesma(EdicaoEtiqueta e) => e.ContaId == conta && comparar.Equals(e.Chave, etiqueta.Chave);
        var anterior = opcoes.Catalogo(conta, []).FirstOrDefault(e => comparar.Equals(e.Chave, etiqueta.Chave));
        var nova = opcoes.SalvarEtiqueta(etiqueta, somenteCor);
        var campos = somenteCor ? CamposEtiqueta.Cor : anterior == null ? CamposEtiqueta.Todos :
            (anterior.Nome != etiqueta.Nome ? CamposEtiqueta.Nome : 0) |
            (anterior.Cor != etiqueta.Cor ? CamposEtiqueta.Cor : 0) |
            (anterior.Tipo != etiqueta.Tipo ? CamposEtiqueta.Tipo : 0) |
            (anterior.Ordem != etiqueta.Ordem ? CamposEtiqueta.Ordem : 0);
        if (campos == 0) return opcoes;
        campos |= opcoes.EdicoesEtiquetas.FirstOrDefault(Mesma)?.Campos ?? 0;
        return nova with { EdicoesEtiquetas = [.. opcoes.EdicoesEtiquetas.Where(e => !Mesma(e)),
            new(conta, etiqueta.Chave, Guid.NewGuid(), campos)] };
    }

    static bool Valido(Item item, bool gmail) =>
        item is { Chave.Length: > 0 and <= 1024, Nome.Length: > 0 and <= 512 } &&
        !string.IsNullOrWhiteSpace(item.Nome) && !item.Nome.Any(char.IsControl) &&
        CorreioMailKit.ChaveValida(item.Chave, gmail) && PaletaEtiquetasEmail.Valida(item.Cor) &&
        Enum.IsDefined(item.Tipo) && (item.Campos & ~CamposEtiqueta.Todos) == 0;

    // Uma semente (id vazio) só preenche uma chave ausente. Um PC antigo não
    // pode desfazer um ajuste que já chegou de outro. Para edições concorrentes,
    // aplicar na ordem de UID e somente nos campos efetivamente alterados.
    sealed class Diario(bool gmail)
    {
        public readonly Dictionary<string, Item> Atuais = new(Etiqueta.Comparador(gmail));
        public readonly HashSet<Guid> Recebidas = [];

        public void Ler(IReadOnlyList<string> dados)
        {
            foreach (var texto in dados)
            {
                Registro? registro;
                if (string.IsNullOrWhiteSpace(texto) || Encoding.UTF8.GetByteCount(texto) > Limite)
                    throw new InvalidDataException("Tamanho inválido no catálogo de etiquetas.");
                try { registro = JsonSerializer.Deserialize<Registro>(texto); }
                catch (JsonException e) { throw new InvalidDataException("Catálogo de etiquetas inválido.", e); }
                if (registro is not { Versao: 1, Itens.Length: > 0 and <= 128 })
                    throw new InvalidDataException("Versão ou estrutura de catálogo incompatível.");
                foreach (var item in registro.Itens)
                {
                    if (!Valido(item, gmail) || item.Campos == 0)
                        throw new InvalidDataException("Etiqueta remota inválida.");
                    if (item.Id != Guid.Empty && !Recebidas.Add(item.Id)) continue;
                    if (Atuais.TryAdd(item.Chave, item) || item.Id == Guid.Empty) continue;
                    var antiga = Atuais[item.Chave];
                    Atuais[item.Chave] = antiga with
                    {
                        Nome = item.Campos.HasFlag(CamposEtiqueta.Nome) ? item.Nome : antiga.Nome,
                        Cor = item.Campos.HasFlag(CamposEtiqueta.Cor) ? item.Cor : antiga.Cor,
                        Tipo = item.Campos.HasFlag(CamposEtiqueta.Tipo) ? item.Tipo : antiga.Tipo,
                        Ordem = item.Campos.HasFlag(CamposEtiqueta.Ordem) ? item.Ordem : antiga.Ordem
                    };
                }
            }
        }
    }

    public static async Task<Preferencias> SincronizarAsync(Preferencias opcoes, string id,
        ICatalogoRemoto servidor, CancellationToken ct, IReadOnlyList<string>? anunciadas = null)
    {
        ct.ThrowIfCancellationRequested();
        var gmail = opcoes.UsaMarcadoresGmail(id);
        var comparar = opcoes.ComparadorEtiquetas(id);
        var diario = new Diario(gmail);
        diario.Ler(await servidor.LerCatalogoAsync(ct).ConfigureAwait(false));
        var fila = opcoes.EdicoesEtiquetas.Where(e => e.ContaId == id).ToDictionary(e => e.Chave, comparar);
        var enviar = new List<Item>();
        foreach (var local in opcoes.Catalogo(id, [], anunciadas))
        {
            ct.ThrowIfCancellationRequested();
            var edicao = fila.GetValueOrDefault(local.Chave);
            // Incluir os responsáveis reconhecidos nas FLAGS da Entrada mesmo
            // quando este perfil ainda não escolheu uma cor personalizada.
            bool automatica = local.OrigemCor == OrigemCorEtiqueta.Automatica &&
                (gmail || local.Tipo != TipoEtiqueta.Responsavel);
            if (edicao == null && (diario.Atuais.ContainsKey(local.Chave) || automatica) ||
                edicao != null && diario.Recebidas.Contains(edicao.Id)) continue;
            var item = new Item(local.Chave, local.Nome, local.Cor, local.Tipo, local.Ordem,
                edicao?.Id ?? Guid.Empty, edicao?.Campos ?? CamposEtiqueta.Todos);
            if (Valido(item, gmail)) enviar.Add(item);
            else if (edicao != null) throw new InvalidDataException("Confira a etiqueta antes de sincronizar.");
        }
        if (enviar.Count != 0)
        {
            for (int inicio = 0; inicio < enviar.Count;)
            {
                int tamanho = Math.Min(128, enviar.Count - inicio);
                string json;
                while (true)
                {
                    json = JsonSerializer.Serialize(new Registro(1, [.. enviar.GetRange(inicio, tamanho)]));
                    if (Encoding.UTF8.GetByteCount(json) <= Limite) break;
                    if (tamanho == 1) throw new InvalidDataException("Etiqueta excede o tamanho permitido.");
                    tamanho /= 2;
                }
                await servidor.AcrescentarCatalogoAsync(json, ct).ConfigureAwait(false);
                inicio += tamanho;
            }
            diario = new Diario(gmail);
            diario.Ler(await servidor.LerCatalogoAsync(ct).ConfigureAwait(false));
            if (enviar.Any(item => !diario.Atuais.ContainsKey(item.Chave)) ||
                fila.Values.Any(e => !diario.Recebidas.Contains(e.Id)))
                throw new IOException("O servidor ainda não confirmou o catálogo.");
        }
        ct.ThrowIfCancellationRequested();
        var itens = opcoes.Etiquetas.ToList();
        var indices = itens.Select((e, i) => (e, i)).Where(x => x.e.ContaId == id && (!gmail || !x.e.ImportadaImap || x.e.MarcadorGmail))
            .DistinctBy(x => x.e.Chave, comparar).ToDictionary(x => x.e.Chave, x => x.i, comparar);
        foreach (var item in diario.Atuais.Values)
        {
            if (indices.TryGetValue(item.Chave, out var indice))
            {
                var e = itens[indice];
                if (e.Nome == item.Nome && e.Cor == item.Cor && e.Tipo == item.Tipo && e.Ordem == item.Ordem) continue;
                itens[indice] = e with { Nome = item.Nome, Cor = item.Cor, Tipo = item.Tipo, Ordem = item.Ordem,
                    OrigemCor = OrigemCorEtiqueta.Local };
            }
            else itens.Add(new(id, item.Chave, item.Nome, item.Cor, item.Tipo, item.Ordem)
                { OrigemCor = OrigemCorEtiqueta.Local, MarcadorGmail = gmail });
        }
        if (fila.Count == 0 && itens.SequenceEqual(opcoes.Etiquetas)) return opcoes;
        return opcoes with { Etiquetas = [.. itens], EdicoesEtiquetas = opcoes.EdicoesEtiquetas
            .Where(e => e.ContaId != id || !diario.Recebidas.Contains(e.Id)).ToArray() };
    }
}
