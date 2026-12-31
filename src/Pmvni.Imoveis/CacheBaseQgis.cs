namespace Pmvni.Imoveis;

/// <summary>Uma base de leitura por sessão do Editor. As consultas usam a instância já indexada,
/// mas cada uma confere a pasta e as fontes em segundo plano, inclusive em unidades de rede.</summary>
public sealed class CacheBaseQgis
{
    public static CacheBaseQgis Sessao { get; } = new();

    sealed class Entrada(string pasta)
    {
        public readonly string Pasta = pasta;
        public readonly SemaphoreSlim Leitura = new(1, 1);
        public BaseQgis? Base;
    }

    readonly Lock trava = new();
    Entrada? atual;

    // Uma carga anterior ainda em curso só pode preencher a entrada antiga.
    public void Invalidar()
    {
        lock (trava) atual = null;
    }

    public BaseQgis Obter(string pasta, IProgress<string>? progresso = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(pasta);
        var raiz = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta));
        Entrada entrada;
        lock (trava)
        {
            if (atual is null || !string.Equals(atual.Pasta, raiz, StringComparison.OrdinalIgnoreCase))
                atual = new Entrada(raiz);
            entrada = atual;
        }

        // Não segure a trava da sessão durante E/S. Cancelar uma espera não cancela a leitura de outro pedido.
        entrada.Leitura.Wait(ct);
        try
        {
            progresso?.Report("Conferindo os arquivos da pasta…");
            var antes = FontesQgis.Verificar(entrada.Pasta, ct);
            ct.ThrowIfCancellationRequested();
            var anterior = entrada.Base;
            if (anterior is { LeituraIncompleta: false } && MesmasFontes(anterior.Inventario, antes)) return anterior;
            entrada.Base = null;
            for (var tentativa = 0; tentativa < 2; tentativa++)
            {
                var nova = BaseQgis.Ler(antes, progresso, ct);
                var depois = FontesQgis.Verificar(entrada.Pasta, ct);
                ct.ThrowIfCancellationRequested();
                if (MesmasFontes(antes, depois))
                {
                    // Releia a parcial para recuperar arquivos antes bloqueados. Se os dados e as
                    // limitações persistirem, preserve os índices selecionados no visor e no relatório.
                    if (anterior is { LeituraIncompleta: true } && nova.LeituraIncompleta &&
                        MesmasFontes(anterior.Inventario, depois) && MesmaLeitura(anterior, nova, ct))
                        nova = anterior;
                    entrada.Base = nova;
                    return nova;
                }
                antes = depois;
            }
            throw new IOException("Os arquivos da base QGIS estão mudando. Aguarde o fim da atualização e tente novamente.");
        }
        finally { entrada.Leitura.Release(); }
    }

    // Um novo arquivo pode alterar a camada escolhida, mesmo que o SHP anterior permaneça intacto.
    static bool MesmasFontes(Inventario a, Inventario b) =>
        a.Identidade == b.Identidade && a.LeituraParcial == b.LeituraParcial && a.BaseCadastral == b.BaseCadastral && a.Arquivos.Count == b.Arquivos.Count &&
        a.Camadas.SequenceEqual(b.Camadas) && a.Avisos.SequenceEqual(b.Avisos) &&
        a.Arquivos.OrderBy(f => f.Relativo, StringComparer.OrdinalIgnoreCase)
            .SequenceEqual(b.Arquivos.OrderBy(f => f.Relativo, StringComparer.OrdinalIgnoreCase));

    // Só no caminho de recuperação. Compare os dados já lidos, sem percorrer os arquivos da rede outra vez.
    static bool MesmaLeitura(BaseQgis a, BaseQgis b, CancellationToken ct)
    {
        if (!a.Avisos.SequenceEqual(b.Avisos) || a.Cadastro.Origem != b.Cadastro.Origem ||
            !a.Cadastro.Fontes.SequenceEqual(b.Cadastro.Fontes) || !a.Cadastro.Campos.SequenceEqual(b.Cadastro.Campos) ||
            a.Cadastro.Registros.Count != b.Cadastro.Registros.Count) return false;
        foreach (var (x, y) in a.Cadastro.Registros.Zip(b.Cadastro.Registros))
        {
            ct.ThrowIfCancellationRequested();
            if (x.LinhaFonte != y.LinhaFonte || !x.Campos.SequenceEqual(y.Campos)) return false;
        }
        foreach (var camada in Enum.GetValues<Camada>())
        {
            var esquerda = a[camada];
            var direita = b[camada];
            if (esquerda is null && direita is null) continue;
            if (esquerda is null || direita is null || esquerda.Geografica != direita.Geografica ||
                esquerda.Feicoes.Count != direita.Feicoes.Count) return false;
            foreach (var (x, y) in esquerda.Feicoes.Zip(direita.Feicoes))
            {
                ct.ThrowIfCancellationRequested();
                if (x.Indice != y.Indice || !x.Atributos.SequenceEqual(y.Atributos) ||
                    x.Geometria is null || y.Geometria is null || !x.Geometria.EqualsExact(y.Geometria)) return false;
            }
        }
        return a.Mobilidade.MesmaLeitura(b.Mobilidade, ct);
    }
}

public sealed partial class MobilidadePmu
{
    internal bool MesmaLeitura(MobilidadePmu outra, CancellationToken ct)
    {
        static bool Iguais(Registro x, Registro y) =>
            x.Tabela == y.Tabela && x.Id == y.Id && x.Atributos.SequenceEqual(y.Atributos);
        if (!Totais.SequenceEqual(outra.Totais) || !largurasDoVisor.SequenceEqual(outra.largurasDoVisor) ||
            vias.Count != outra.vias.Count || feicoes.Count != outra.feicoes.Count) return false;
        foreach (var (via, linhas) in vias)
        {
            ct.ThrowIfCancellationRequested();
            if (!outra.vias.TryGetValue(via, out var outras) || linhas.Count != outras.Count ||
                !linhas.Zip(outras, Iguais).All(igual => igual)) return false;
        }
        foreach (var (x, y) in feicoes.Zip(outra.feicoes))
        {
            ct.ThrowIfCancellationRequested();
            if (x.Via != y.Via || x.Tema != y.Tema || !x.Forma.EqualsExact(y.Forma) || !Iguais(x.Registro, y.Registro)) return false;
        }
        return true;
    }
}
