using System.Text.Json;

namespace Pmvni.Correio.Migracao;

public sealed partial class MigradorCorreio
{
    sealed record Revisao(Preferencias Antes, Preferencias Depois);

    static bool Mesmos<T>(T a, T b) => JsonSerializer.SerializeToUtf8Bytes(a).AsSpan()
        .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b));

    static string Tag(Etiqueta e) => e.ContaId + "\0" + e.Chave;
    static string Referencia(ReferenciaEtiqueta e) => e.ContaId + "\0" + e.Nome;
    static string Regra(RegraLocal r) => r.ContaId + "\0" + r.Nome;
    static string Pessoa(PessoaCorreio p) => p.Origem ?? p.ContaId + "\0" + p.Nome + "\0" + p.Enderecos;
    static string Evento(Compromisso c) => c.Origem ?? c.ContaId + "\0" + c.Id;
    static string Identidade(VinculoIdentidade c) => c.ContaId + "\0" + c.Endereco;
    static string Protecao(SegurancaIdentidade c) => c.ContaId + "\0" + c.Endereco;

    static Etiqueta[] MesclarEtiquetas(Preferencias atual, Preferencias importada)
    {
        var resultado = atual.Etiquetas.ToList();
        foreach (var grupo in importada.Etiquetas.GroupBy(e => e.ContaId))
        {
            var indices = new Dictionary<string, int>(atual.ComparadorEtiquetas(grupo.Key));
            for (int i = 0; i < resultado.Count; i++)
                if (resultado[i].ContaId == grupo.Key) indices.TryAdd(resultado[i].Chave, i);
            foreach (var anterior in grupo)
            {
                if (indices.TryAdd(anterior.Chave, resultado.Count)) resultado.Add(anterior);
                else if (!atual.UsaMarcadoresGmail(grupo.Key) && anterior.OrigemCor == OrigemCorEtiqueta.Importada &&
                    resultado[indices[anterior.Chave]] is { OrigemCor: OrigemCorEtiqueta.Automatica } existente)
                    resultado[indices[anterior.Chave]] = existente with
                        { Cor = anterior.Cor, OrigemCor = OrigemCorEtiqueta.Importada };
            }
        }
        return [.. resultado];
    }

    static Preferencias Mesclar(Preferencias atual, Preferencias importada, string nome)
    {
        static T[] Adicionar<T>(T[] anteriores, T[] novas, Func<T, string> chave)
        {
            var chaves = anteriores.Select(chave).ToHashSet(StringComparer.Ordinal);
            return [.. anteriores, .. novas.Where(n => chaves.Add(chave(n)))];
        }
        bool nova = atual.Contas.Length == 0 && atual.ImportacaoCorreio is null;
        return atual with
        {
            ImportacaoCorreio = nome,
            ImportacaoRevertida = false,
            Contas = Adicionar(atual.Contas, importada.Contas, c => c.Id),
            Etiquetas = MesclarEtiquetas(atual, importada),
            ReferenciasEtiquetas = Adicionar(atual.ReferenciasEtiquetas, importada.ReferenciasEtiquetas, Referencia),
            Regras = Adicionar(atual.Regras, importada.Regras, Regra),
            Pessoas = Adicionar(atual.Pessoas, importada.Pessoas, Pessoa),
            Agenda = Adicionar(atual.Agenda, importada.Agenda, Evento),
            Provedores = Adicionar(atual.Provedores, importada.Provedores, p => p.Id),
            VinculosIdentidades = Adicionar(atual.VinculosIdentidades, importada.VinculosIdentidades, Identidade),
            SegurancaIdentidades = Adicionar(atual.SegurancaIdentidades, importada.SegurancaIdentidades, Protecao),
            Compacta = nova ? importada.Compacta : atual.Compacta,
            RecentesPrimeiro = nova ? importada.RecentesPrimeiro : atual.RecentesPrimeiro,
            Notificar = nova ? importada.Notificar : atual.Notificar,
            MostrarPrevia = nova ? importada.MostrarPrevia : atual.MostrarPrevia,
            Silenciosa = nova ? importada.Silenciosa : atual.Silenciosa
        };
    }

    // A reversão retira apenas entradas criadas por esta geração se elas não foram editadas.
    // Contas reautenticadas, com vínculos novos ou com configuração revista permanecem disponíveis.
    static Preferencias Desfazer(Preferencias atual, Revisao revisao)
    {
        var antes = revisao.Antes;
        var depois = revisao.Depois;
        var manterConta = new HashSet<string>(StringComparer.Ordinal);
        void ProtegerEditados<T>(T[] atuais, T[] aplicados, Func<T, string> conta, Func<T, string> chave)
        {
            var conhecidos = aplicados.DistinctBy(chave).ToDictionary(chave);
            foreach (var registro in atuais)
                if (!conhecidos.TryGetValue(chave(registro), out var original) || !Mesmos(original, registro))
                    manterConta.Add(conta(registro));
        }
        ProtegerEditados(atual.Contas, depois.Contas, c => c.Id, c => c.Id);
        ProtegerEditados(atual.Etiquetas, depois.Etiquetas, e => e.ContaId, Tag);
        ProtegerEditados(atual.Regras, depois.Regras, e => e.ContaId, Regra);
        ProtegerEditados(atual.VinculosIdentidades, depois.VinculosIdentidades, e => e.ContaId, Identidade);
        ProtegerEditados(atual.SegurancaIdentidades, depois.SegurancaIdentidades, e => e.ContaId, Protecao);
        manterConta.UnionWith(atual.Favoritos.Select(f => f.ContaId));
        manterConta.UnionWith(atual.Acoes.Select(f => f.ContaId));
        manterConta.UnionWith(atual.Conversas.Where(c => c.Referencia.HasValue).Select(c => c.Referencia!.Value.ContaId));
        manterConta.UnionWith(atual.Pessoas.Select(p => p.ContaId));
        manterConta.UnionWith(atual.Agenda.Select(e => e.ContaId));
        manterConta.UnionWith(atual.Provedores.Select(p => p.ContaId));
        manterConta.UnionWith(atual.Contas.Where(c => c.Ativa).Select(c => c.Id));
        // Uma caixa que já existia permanece por definição. Sua atividade não impede
        // retirar regras e etiquetas sem edição que tenham vindo desta importação.
        manterConta.ExceptWith(antes.Contas.Select(c => c.Id));

        T[] Reverter<T>(T[] atuais, T[] inalterados, T[] aplicados, Func<T, string> chave, Func<T, string>? conta = null)
        {
            var preexistentes = inalterados.Select(chave).ToHashSet(StringComparer.Ordinal);
            var criados = aplicados.Where(t => !preexistentes.Contains(chave(t))).ToDictionary(chave);
            return atuais.Where(t => conta != null && manterConta.Contains(conta(t)) ||
                !criados.TryGetValue(chave(t), out var gravado) || !Mesmos(t, gravado)).ToArray();
        }
        static bool Restaurar(bool agora, bool antes, bool depois) => agora == depois ? antes : agora;

        var contas = Reverter(atual.Contas, antes.Contas, depois.Contas, c => c.Id, c => c.Id);
        var coresAnteriores = antes.Etiquetas.Where(e => e.OrigemCor == OrigemCorEtiqueta.Automatica)
            .DistinctBy(Tag).ToDictionary(Tag);
        var aplicadas = depois.Etiquetas.DistinctBy(Tag).ToDictionary(Tag);
        var etiquetas = Reverter(atual.Etiquetas, antes.Etiquetas, depois.Etiquetas, Tag, e => e.ContaId)
            .Select(e => coresAnteriores.TryGetValue(Tag(e), out var anterior) &&
                aplicadas.GetValueOrDefault(Tag(e)) == e ? anterior : e).ToArray();
        return atual with
        {
            ImportacaoCorreio = antes.ImportacaoCorreio,
            ImportacaoRevertida = true,
            Contas = contas,
            ContasGmail = atual.ContasGmail.Where(id => contas.Any(c => c.Id == id)).ToArray(),
            Etiquetas = etiquetas,
            ReferenciasEtiquetas = Reverter(atual.ReferenciasEtiquetas, antes.ReferenciasEtiquetas,
                depois.ReferenciasEtiquetas, Referencia, e => e.ContaId),
            Regras = Reverter(atual.Regras, antes.Regras, depois.Regras, Regra, e => e.ContaId),
            Pessoas = Reverter(atual.Pessoas, antes.Pessoas, depois.Pessoas, Pessoa),
            Agenda = Reverter(atual.Agenda, antes.Agenda, depois.Agenda, Evento),
            Provedores = Reverter(atual.Provedores, antes.Provedores, depois.Provedores, p => p.Id),
            SegurancaIdentidades = Reverter(atual.SegurancaIdentidades, antes.SegurancaIdentidades,
                depois.SegurancaIdentidades, Protecao, e => e.ContaId),
            VinculosIdentidades = Reverter(atual.VinculosIdentidades, antes.VinculosIdentidades,
                depois.VinculosIdentidades, Identidade, e => e.ContaId),
            Compacta = Restaurar(atual.Compacta, antes.Compacta, depois.Compacta),
            RecentesPrimeiro = Restaurar(atual.RecentesPrimeiro, antes.RecentesPrimeiro, depois.RecentesPrimeiro),
            Notificar = Restaurar(atual.Notificar, antes.Notificar, depois.Notificar),
            MostrarPrevia = Restaurar(atual.MostrarPrevia, antes.MostrarPrevia, depois.MostrarPrevia),
            Silenciosa = Restaurar(atual.Silenciosa, antes.Silenciosa, depois.Silenciosa)
        };
    }
}
