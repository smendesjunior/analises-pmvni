namespace Pmvni.Correio.Migracao;

public sealed partial class MigradorCorreio
{
    internal bool TemPerfilAnterior => File.Exists(Resolver(perfil, "prefs.js"));

    // Uma sessão breve, só para leitura e gravação locais. A atualização pode ocorrer mesmo
    // com a sincronização em segundo plano desativada. O bloqueio é o mesmo do correio em uso.
    internal async Task<RelatorioMigracao?> PrepararAtualizacaoAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!TemPerfilAnterior) return null;
        var cofre = new CofreCorreio(Resolver(raiz, "Nativo"));
        await using var central = new CentralCorreio(cofre, (_, _) =>
            throw new InvalidOperationException("A importação do perfil não abre conexões."));
        return await PrepararAtualizacaoAsync(central, null, ct).ConfigureAwait(false);
    }

    // A janela compartilha a sessão local. Copiar o perfil pode levar minutos e
    // não deve tomar o bloqueio de uma segunda sessão nem atrasar a caixa nativa.
    internal async Task<RelatorioMigracao?> PrepararAtualizacaoAsync(CentralCorreio central,
        IProgress<string>? progresso, CancellationToken ct)
    {
        if (!TemPerfilAnterior) return null;
        if (!central.Cofre.DiretorioPrivado.Equals(Resolver(raiz, "Nativo"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O perfil e a sessão de e-mail pertencem a instalações diferentes.");
        var resultado = await ImportarAsync(central, progresso, automatica: true, ct).ConfigureAwait(false);
        return resultado.Encontrado ? resultado : null;
    }

    static void ConferirEspaco(EntradaPerfil[] arquivos, string copia, CancellationToken ct)
    {
        // A retomada já tem uma parte da cópia. Não pedir esse espaço duas vezes.
        long necessario = 0;
        bool retomando = Directory.Exists(copia);
        foreach (var entrada in arquivos)
        {
            ct.ThrowIfCancellationRequested();
            if (!entrada.Pasta && !(retomando && File.Exists(Resolver(copia, entrada.Relativo))))
                necessario = checked(necessario + entrada.Tamanho);
        }
        if (new DriveInfo(Path.GetPathRoot(copia)!).AvailableFreeSpace < necessario + 256L * 1024 * 1024)
            throw new IOException("Não há espaço para a cópia do perfil de e-mail.");
    }
}

internal sealed partial class LeitorDePerfil
{
    // Reconhecer uma conta já configurada sem ler, mover ou regravar a autorização do titular.
    // Um endereço sozinho não identifica a caixa, o servidor de saída nem o meio de acesso.
    internal void AssociarContasExistentes(Conta[] existentes)
    {
        if (existentes.Length == 0) return;
        static bool MesmoServidor(Servidor a, Servidor b) =>
            Igual.Equals(a.Host, b.Host) && a.Porta == b.Porta && a.Usuario == b.Usuario &&
            a.Tls == b.Tls && a.Autenticacao == b.Autenticacao;
        static bool MesmaCaixa(Conta a, Conta b) => Igual.Equals(a.Endereco, b.Endereco) &&
            MesmoServidor(a.Imap, b.Imap) && MesmoServidor(a.Smtp, b.Smtp);

        var mapa = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var origem in contas)
        {
            if (existentes.Any(c => c.Id == origem.Id)) continue;
            var candidatas = existentes.Where(c => MesmaCaixa(c, origem)).Take(2).ToArray();
            if (candidatas is not [var destino] || contas.Count(c => MesmaCaixa(c, origem)) != 1 ||
                contas.Any(c => c.Id == destino.Id)) continue;
            mapa.Add(origem.Id, destino.Id);
        }
        if (mapa.Count == 0) return;
        // Mesclar mantém a conta nativa inteira, inclusive identidades, segurança e preferências
        // de envio. Associar apenas itens locais e regras pausadas ao mesmo identificador.
        vinculos.RemoveAll(v => mapa.ContainsKey(v.ContaId));
        seguranca.RemoveAll(v => mapa.ContainsKey(v.ContaId));
        pendencias.RemoveAll(v => mapa.ContainsKey(v.ContaId));
        for (int i = 0; i < contas.Count; i++)
            if (mapa.TryGetValue(contas[i].Id, out var id)) contas[i] = contas[i] with { Id = id };
        for (int i = 0; i < resumos.Count; i++)
            if (mapa.TryGetValue(resumos[i].Id, out var id)) resumos[i] = resumos[i] with { Id = id };
        for (int i = 0; i < etiquetas.Count; i++)
            if (mapa.TryGetValue(etiquetas[i].ContaId, out var id)) etiquetas[i] = etiquetas[i] with { ContaId = id };
        for (int i = 0; i < regras.Count; i++)
            if (mapa.TryGetValue(regras[i].ContaId, out var id)) regras[i] = regras[i] with { ContaId = id };
        Avisar("Para caixas já configuradas, o Editor manteve o acesso, as identidades e as assinaturas atuais.");
    }
}
