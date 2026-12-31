using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pmvni.Acompanhamento;

/// <summary>O novo valor de uma célula: texto, data ou número; tudo null = apagar o conteúdo (o estilo fica).</summary>
public sealed record ValorNovo(string? Texto = null, DateTime? Data = null, double? Numero = null)
{
    public static readonly ValorNovo Vazio = new();
    public bool EhVazio => string.IsNullOrEmpty(Texto) && Data is null && Numero is null;
}

/// <summary>Uma mudança numa linha: <see cref="Linha"/> null = processo novo (vai para a primeira linha livre da tabela).
/// <see cref="ProcessoEsperado"/> confere que a linha ainda é daquele processo (a planilha pode ter mudado no Excel); se não for, a linha
/// é procurada pelo número do processo. <see cref="Excluir"/> apaga os valores da linha (os estilos e as fórmulas ficam).
/// <see cref="SomenteSeVazias"/> (preenchimento automático): cada valor só entra se a célula ainda estiver vazia na hora de gravar.</summary>
public sealed record Alteracao(int? Linha, string? ProcessoEsperado, IReadOnlyDictionary<int, ValorNovo> Valores, bool Excluir = false, bool SomenteSeVazias = false)
{
    // A fila mantém apenas as impressões dos valores anteriores, sem duplicar dados da linha no disco.
    public IReadOnlyDictionary<int, string>? Originais { get; init; }
    /// <summary>Substituição intencional de fórmulas nas colunas indicadas. A edição comum nunca autoriza essa operação.</summary>
    public IReadOnlySet<int>? SubstituirFormulas { get; init; }

    public Alteracao ComConferencia(PlanilhaLida origem)
    {
        if (Linha is not int numero || SomenteSeVazias || Originais is not null) return this;
        var linha = origem.Linhas.FirstOrDefault(l => l.Linha == numero);
        var indices = Excluir ? origem.Colunas.Select(c => c.Indice) : Valores.Keys;
        return this with { Originais = indices.ToDictionary(i => i, i => linha is null ? "" : Versao(linha.Celula(i))) };
    }

    internal static string Versao(Celula celula)
    {
        // A atualização do resultado em cache do Excel não é uma edição da fórmula.
        var valor = celula.Formula is { } f ? "f" + f : celula.Numero is { } n
            ? FormattableString.Invariant($"n{celula.DeslocamentoData}/{n:R}") : "t" + celula.Texto;
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(valor)));
    }
}

/// <summary>A planilha está aberta (travada) em outro programa, normalmente o Excel.</summary>
public sealed class PlanilhaEmUsoException(string mensagem, Exception interna) : IOException(mensagem, interna);

/// <summary>A linha que o app ia mudar não é mais daquele processo, e o processo não foi achado na planilha.</summary>
public class ConflitoPlanilhaException(string mensagem) : Exception(mensagem);

/// <summary>A confirmação vale apenas para a versão que o analista acabou de conferir.</summary>
public sealed class ConflitoCelulaException(string mensagem, int alteracao, int coluna, string versao) : ConflitoPlanilhaException(mensagem)
{
    public IReadOnlyList<Alteracao> Confirmar(IReadOnlyList<Alteracao> lote)
    {
        var resultado = lote.ToArray();
        var a = resultado[alteracao];
        var originais = new Dictionary<int, string>(a.Originais!) { [coluna] = versao };
        resultado[alteracao] = a with { Originais = originais };
        return resultado;
    }
}

/// <summary>Resultado da gravação para a janela que precisa atualizar a lista na sequência.</summary>
public sealed class GravacaoPlanilha
{
    public IReadOnlyList<int> Linhas { get; }
    internal PlanilhaLida Conferida { get; }
    internal ReadOnlyMemory<byte> Conteudo { get; }
    internal GravacaoPlanilha(IReadOnlyList<int> linhas, PlanilhaLida conferida, ReadOnlyMemory<byte> conteudo)
        => (Linhas, Conferida, Conteudo) = (linhas, conferida, conteudo);

    public PlanilhaLida LerAtual(string? aba) => LeitorPlanilha.Ler(Conferida.Caminho, aba, this);
}

/// <summary>Grava as mudanças do app na planilha, mexendo só nas células alteradas: formatação condicional, validações, tabela, fórmulas,
/// imagens e o restante do pacote ficam como estão. Antes de gravar, guarda uma cópia do arquivo em <c>pastaCopias</c> (as 15 últimas
/// de cada planilha). O arquivo é aberto exclusivo: aberto no Excel, a gravação falha com <see cref="PlanilhaEmUsoException"/> e nada muda.
/// A versão nova é escrita num <c>.tmp</c> ao lado, conferida relendo e só então trocada (<c>File.Replace</c>), como o pacote do relatório:
/// uma falha no meio nunca deixa a planilha pela metade.</summary>
public static class GravadorPlanilha
{
    static readonly XNamespace S = PacoteXlsx.S;
    const string MsgEmUso = "A planilha está aberta em outro programa (provavelmente o Excel). Feche-a e tente de novo.";

    /// <summary>Aplica as alterações na aba <paramref name="aba"/> (null = a primeira) e devolve a linha de cada uma (na ordem recebida).
    /// <paramref name="novaColuna"/>: o título de uma coluna que ainda não existe (ex.: "INSCRIÇÃO IMOBILIÁRIA"); se já há uma coluna
    /// equivalente (mesmo ao lado da tabela do Excel, fora dela), ela é usada; senão é criada na primeira coluna livre à direita da última,
    /// dentro da tabela, antes das alterações. Os valores postos em <see cref="IndiceDaNovaColuna"/> vão para onde a coluna ficou.
    /// <paramref name="cabecalhosOriginais"/> guarda os índices e títulos lidos ao editar, sem a coluna virtual, para conferir o destino
    /// das alterações mesmo quando outra gravação mudou a tabela enquanto elas aguardavam. Nessas edições do app, a verificação
    /// de processo repetido é refeita com os dados em disco.</summary>
    public static IReadOnlyList<int> Gravar(string caminho, IReadOnlyList<Alteracao> alteracoes, string? pastaCopias = null, DateTime? hoje = null, string? aba = null,
        string? novaColuna = null, IReadOnlyDictionary<int, string>? cabecalhosOriginais = null)
        => GravarConferindo(caminho, alteracoes, pastaCopias, hoje, aba, novaColuna, cabecalhosOriginais).Linhas;

    public static GravacaoPlanilha GravarConferindo(string caminho, IReadOnlyList<Alteracao> alteracoes, string? pastaCopias = null,
        DateTime? hoje = null, string? aba = null, string? novaColuna = null, IReadOnlyDictionary<int, string>? cabecalhosOriginais = null)
        => GravarComTrava(caminho, alteracoes, null, pastaCopias, hoje, aba, novaColuna, cabecalhosOriginais);

    internal static GravacaoPlanilha GravarComTrava(string caminho, IReadOnlyList<Alteracao> alteracoes, Action? antesDaTroca,
        string? pastaCopias = null, DateTime? hoje = null, string? aba = null, string? novaColuna = null,
        IReadOnlyDictionary<int, string>? cabecalhosOriginais = null)
    {
        var pastaPlanilha = Path.GetDirectoryName(Path.GetFullPath(caminho))!;
        var tmp = ArquivoGerado.Caminho(Path.Combine(pastaPlanilha, "~" + Path.GetFileName(caminho) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp"));
        var anterior = CaminhoConflito(pastaPlanilha, caminho);
        var criouTemporario = false;
        // O Windows permite a substituição atômica com Delete, sem liberar leitura ou escrita no arquivo em edição.
        FileStream fs;
        try { fs = new FileStream(caminho, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete); }
        catch (IOException e) when (e is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new PlanilhaEmUsoException(MsgEmUso, e);
        }
        ApagarTemporariosVelhos(pastaPlanilha, Path.GetFileName(caminho));
        try
        {
            GravacaoPlanilha resultado;
            byte[] original;
            using (fs)
            {
                original = new byte[fs.Length];
                fs.ReadExactly(original);

                var ms = new MemoryStream();
                ms.Write(original);
                ms.Position = 0;
                List<int> linhas;
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
                    linhas = PacoteXlsx.Processar(zip, p => Aplicar(p, alteracoes, hoje ?? DateTime.Today, aba, novaColuna, cabecalhosOriginais));
                using (var saida = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    criouTemporario = true;
                    File.SetAttributes(tmp, FileAttributes.Hidden);
                    ms.Position = 0;
                    ms.CopyTo(saida);
                    saida.Flush(true);
                }
                // Confere relendo o .tmp: tem de abrir como planilha, com a mesma aba e as mesmas linhas de processo que a gravação deixou.
                using (var conf = new ZipArchive(new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read), ZipArchiveMode.Read))
                    resultado = new(linhas, PacoteXlsx.Processar(conf, p => LeitorPlanilha.Ler(p, caminho, aba, listarAbas: true)),
                        ms.GetBuffer().AsMemory(0, checked((int)ms.Length)));
                // Só cria a cópia quando o novo arquivo já foi conferido. O original ainda está sob acesso exclusivo.
                if (pastaCopias is not null) GuardarCopia(caminho, original, pastaCopias);
                File.SetAttributes(tmp, FileAttributes.Normal);
                antesDaTroca?.Invoke();
                // O sincronizador ainda pode trocar o nome por outro arquivo. Guarde a versão realmente substituída.
                try { File.Replace(tmp, caminho, anterior, ignoreMetadataErrors: true); }
                catch (IOException e) when (e is not FileNotFoundException and not DirectoryNotFoundException)
                {
                    throw new PlanilhaEmUsoException(MsgEmUso, e);
                }
                criouTemporario = false;
            }
            ConferirSubstituicao(caminho, anterior, original);
            if (pastaCopias is not null) LimitarCopias(caminho, pastaCopias);
            return resultado;
        }
        finally
        {
            try { if (criouTemporario && File.Exists(tmp)) { File.SetAttributes(tmp, FileAttributes.Normal); File.Delete(tmp); } }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static string CaminhoConflito(string pasta, string caminho) => ArquivoGerado.Caminho(
        Path.Combine(pasta, $"Conflito de gravação {Guid.NewGuid():N}{Path.GetExtension(caminho)}"));

    static void ConferirSubstituicao(string caminho, string anterior, byte[] original)
    {
        try
        {
            if (!original.AsSpan().SequenceEqual(File.ReadAllBytes(anterior)))
            {
                // Nunca descarte a versão divergente nem uma terceira gravação entre a troca e a recuperação.
                var preservada = CaminhoConflito(Path.GetDirectoryName(anterior)!, caminho);
                File.Replace(anterior, caminho, preservada, ignoreMetadataErrors: true);
                throw new ConflitoPlanilhaException("Outro programa substituiu a planilha durante a gravação. A versão externa foi restaurada. " +
                    $"Confira a planilha e a cópia preservada em {preservada} antes de tentar de novo.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A troca já ocorreu. Não enfileire uma nova inclusão nem remova a cópia sem conseguir conferi-la.
            throw new ConflitoPlanilhaException($"Não foi possível conferir a versão substituída. Confira a planilha e a cópia em {anterior}. {e.Message}");
        }
        try { File.Delete(anterior); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Temporários de gravações que não terminaram (o editor caiu entre escrever o .tmp e a troca), com mais de 1 hora: saem.</summary>
    static void ApagarTemporariosVelhos(string pasta, string nome)
    {
        try
        {
            var prefixo = "~" + nome + ".";
            foreach (var f in new DirectoryInfo(pasta).EnumerateFiles(prefixo + "*.tmp"))
                if (f.Name.Length == prefixo.Length + 8 + 4 && f.Name.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase) &&
                    f.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                    !f.Name.AsSpan(prefixo.Length, 8).ContainsAnyExcept("0123456789abcdefABCDEF") &&
                    DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromHours(1) && f.LinkTarget is null)
                    try { f.Attributes = FileAttributes.Normal; f.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A pasta das cópias de uma planilha: uma subpasta por arquivo (nome + resumo do caminho), para a limpeza não misturar planilhas.</summary>
    public static string PastaDasCopias(string caminho, string pastaCopias)
    {
        var resumo = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(caminho).ToUpperInvariant())))[..8];
        return Path.Combine(pastaCopias, Path.GetFileNameWithoutExtension(caminho) + " " + resumo);
    }

    static void GuardarCopia(string caminho, byte[] bytes, string pastaCopias)
    {
        var pasta = PastaDasCopias(caminho, pastaCopias);
        Directory.CreateDirectory(pasta);
        // Milissegundos e, se ainda assim o nome existir, um contador: uma cópia nunca sobrescreve outra.
        var baseNome = Path.GetFileNameWithoutExtension(caminho) + " " + DateTime.Now.ToString("yyyy-MM-dd HHmmss-fff", CultureInfo.InvariantCulture);
        // A cópia leva a extensão da planilha: uma .xlsm guardada como .xlsx não abre no Excel na hora de restaurar.
        var ext = Path.GetExtension(caminho) is { Length: > 0 } extensao ? extensao : ".xlsx";
        var destino = Path.Combine(pasta, baseNome + ext);
        for (var k = 2; File.Exists(destino); k++) destino = Path.Combine(pasta, $"{baseNome} ({k}){ext}");
        // Se o disco encher no meio, não deixe uma cópia incompleta entre as de recuperação.
        var fisico = ArquivoGerado.Caminho(destino);
        var criou = false;
        try
        {
            using var f = new FileStream(fisico, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            criou = true;
            f.Write(bytes);
            f.Flush(true);
        }
        catch
        {
            if (criou) try { File.Delete(fisico); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    static void LimitarCopias(string caminho, string pastaCopias)
    {
        var prefixo = Path.GetFileNameWithoutExtension(caminho) + " ";
        var extensao = Path.GetExtension(caminho) is { Length: > 0 } ext ? ext : ".xlsx";
        bool DoEditor(FileInfo f, bool antiga)
        {
            if (!f.Name.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase) ||
                !f.Extension.Equals(antiga ? ".xlsx" : extensao, StringComparison.OrdinalIgnoreCase)) return false;
            var nome = Path.GetFileNameWithoutExtension(f.Name);
            if (nome.Length <= prefixo.Length) return false;
            var data = nome.AsSpan(prefixo.Length);
            var sufixo = data.IndexOf(" (", StringComparison.Ordinal);
            if (!antiga && sufixo >= 0)
            {
                if (data[^1] != ')' || data.Length < sufixo + 4 || data[sufixo + 2] == '0' ||
                    !int.TryParse(data[(sufixo + 2)..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 2)
                    return false;
                data = data[..sufixo];
            }
            return DateTime.TryParseExact(data, antiga ? "yyyy-MM-dd HHmmss" : "yyyy-MM-dd HHmmss-fff",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        }

        void Limitar(string diretorio, bool antiga)
        {
            try
            {
                var dir = new DirectoryInfo(diretorio);
                if (dir.LinkTarget is not null) return;
                var copias = dir.EnumerateFiles().Where(f => DoEditor(f, antiga) && f.LinkTarget is null)
                    .OrderByDescending(f => antiga ? f.LastWriteTimeUtc : f.CreationTimeUtc)
                    .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase);
                foreach (var velho in copias.Skip(15))
                    try { velho.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a gravação já foi concluída
        }

        Limitar(PastaDasCopias(caminho, pastaCopias), antiga: false);
        Limitar(pastaCopias, antiga: true); // Na versão 0.3.0 as cópias ficavam na raiz e não tinham milissegundos.
    }

    /// <summary>O índice que representa a coluna que ainda não existe: o seguinte à última coluna lida. A posição final é escolhida na
    /// gravação (<see cref="AdicionarColuna"/>), que leva para ela os valores postos neste índice.</summary>
    public static int IndiceDaNovaColuna(PlanilhaLida lida) => lida.Colunas.Count == 0 ? 0 : lida.Colunas.Max(c => c.Indice) + 1;

    /// <summary>A coluna lida com esse título (pelo papel ou pelo texto sem acento, caixa e espaços a mais); null se não há.</summary>
    static Coluna? ColunaDeTitulo(PlanilhaLida lida, string titulo) =>
        Planilha.ChaveDe(titulo) is var k && k != ChaveColuna.Outra ? lida.Coluna(k) : lida.Colunas.FirstOrDefault(c => Planilha.MesmoTitulo(c.Titulo, titulo));

    static void ConferirCabecalhos(PlanilhaLida lida, IReadOnlyList<Alteracao> alteracoes, IReadOnlyDictionary<int, string> originais, string? novaColuna)
    {
        var atuais = lida.Colunas.ToDictionary(c => c.Indice, c => c.Titulo);
        var indices = alteracoes.SelectMany(a => a.Valores.Keys).ToHashSet();
        if (alteracoes.Any(a => a.Excluir))
        {
            // Excluir limpa a linha inteira, inclusive células de colunas que possam ter surgido no Excel.
            if (atuais.Count != originais.Count)
                throw new ConflitoPlanilhaException("As colunas da planilha mudaram. Confira a linha antes de excluí-la.");
            indices.UnionWith(originais.Keys);
        }
        var virtualNova = string.IsNullOrWhiteSpace(novaColuna) ? (int?)null : originais.Keys.DefaultIfEmpty(-1).Max() + 1;
        foreach (var i in indices)
        {
            if (i == virtualNova) continue;
            if (!originais.TryGetValue(i, out var antes) || !atuais.TryGetValue(i, out var agora) || Planilha.Normal(antes) != Planilha.Normal(agora))
                throw new ConflitoPlanilhaException($"O cabeçalho da coluna {Planilha.Letra(i)} mudou. Recarregue a planilha e confira os campos antes de tentar de novo.");
        }
    }

    // Sob a mesma trava da gravação, depois de localizar o processo inclusive se a linha mudou.
    static void ConferirValores(PlanilhaLida lida, LinhaProcesso linha, Alteracao a, int posicao, int? indiceNovo, int? virtualNovo)
    {
        if (a.Originais is not { } originais || a.SomenteSeVazias) return;
        var indices = a.Excluir ? lida.Colunas.Select(c => c.Indice) : a.Valores.Keys;
        foreach (var coluna in indices)
        {
            var origem = coluna == indiceNovo ? virtualNovo ?? coluna : coluna;
            var atual = linha.Celula(coluna);
            var versao = Alteracao.Versao(atual);
            if (originais.TryGetValue(origem, out var antes) && antes == versao) continue;
            if (a.Excluir && atual.Formula is not null) continue; // Excluir preserva as fórmulas.
            var campo = lida.Colunas.First(c => c.Indice == coluna);
            var proposta = "Excluir a linha inteira";
            if (!a.Excluir)
            {
                var novo = a.Valores[coluna];
                if (atual.Formula is null && (novo.EhVazio ? atual.EhVazia :
                    novo.Data is { } d ? Planilha.ComoData(atual) == d :
                    novo.Numero is { } n ? atual.Numero == n : atual.Numero is null && atual.Texto == novo.Texto)) continue;
                proposta = novo.Data?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? novo.Numero?.ToString(CultureInfo.CurrentCulture)
                    ?? (novo.EhVazio ? "(em branco)" : novo.Texto!);
            }
            var disco = atual.Formula is { } f ? "=" + f : atual.EhVazia ? "(em branco)" : lida.TextoDe(linha, campo);
            throw new ConflitoCelulaException($"Processo {linha.Processo} • {campo.Titulo} ({campo.Letra}{linha.Linha})\n\n" +
                $"Na planilha\n{disco}\n\nSua alteração\n{proposta}", posicao, origem, versao);
        }
    }

    internal static List<int> Aplicar(PacoteXlsx p, IReadOnlyList<Alteracao> alteracoes, DateTime hoje, string? aba = null, string? novaColuna = null,
        IReadOnlyDictionary<int, string>? cabecalhosOriginais = null)
    {
        var lida = LeitorPlanilha.Ler(p, "", aba);
        if (aba is not null && lida.AbaPedidaAusente)
            throw new ConflitoPlanilhaException($"A aba \"{aba}\" não está mais na planilha (ela mudou fora do app). Recarregue e tente de novo.");
        if (cabecalhosOriginais is not null) ConferirCabecalhos(lida, alteracoes, cabecalhosOriginais, novaColuna);
        var parte = p.Abas.First(a => a.Nome == lida.Aba).Caminho;
        var doc = p.Ler(parte)!;
        int? indiceNovo = null, virtualNovo = null;
        if (novaColuna?.Trim() is { Length: > 0 } titulo)
        {
            // O índice virtual é o da edição. Uma gravação anterior da fila pode ter incorporado outra coluna nessa posição.
            var indices = (cabecalhosOriginais?.Keys ?? lida.Colunas.Select(c => c.Indice)).ToHashSet();
            if (ColunaDeTitulo(lida, titulo) is null)
            {
                if (lida.Protegida)
                    throw new ConflitoPlanilhaException("A aba está protegida. Crie a coluna pelo Excel e recarregue a planilha.");
                AdicionarColuna(p, parte, doc, lida, titulo);
                p.Gravar(parte, doc);
                lida = LeitorPlanilha.Ler(p, "", aba);
                doc = p.Ler(parte)!;
            }
            var alvo = ColunaDeTitulo(lida, titulo)
                ?? throw new ConflitoPlanilhaException($"Não consegui criar a coluna \"{titulo}\" na planilha. Crie-a no Excel, à direita da última coluna, e tente de novo.");
            indiceNovo = alvo.Indice;
            virtualNovo = indices.DefaultIfEmpty(-1).Max() + 1;
            alteracoes = alteracoes.Select(a => a.Valores.Keys.All(indices.Contains) ? a : a with
            {
                Valores = a.Valores.GroupBy(kv => indices.Contains(kv.Key) ? kv.Key : alvo.Indice).ToDictionary(g => g.Key, g => g.First().Value),
            }).ToList();
        }
        var dados = doc.Root!.Element(S + "sheetData")!;
        var colunaProcesso = lida.Coluna(ChaveColuna.Processo);
        var fimTabela = lida.FimTabela;
        var ultimaInserida = fimTabela;
        var colunas = lida.Colunas.Select(c => c.Indice).ToList();
        var ocupadas = lida.Linhas.Select(l => l.Linha).ToHashSet();
        var modelo = lida.Linhas.Count > 0 ? lida.Linhas[0].Linha : lida.LinhaCabecalho + 1;
        var resultado = new List<int>();
        HashSet<string>? protocolos = null;

        var porLinha = lida.Linhas.ToDictionary(x => x.Linha);
        foreach (var a in alteracoes)
        {
            if (lida.Protegida && (a.Linha is null || a.Excluir))
                throw new ConflitoPlanilhaException("A aba está protegida. Inclua ou exclua processos pelo Excel.");
            int linha;
            if (a.Linha is { } l)
            {
                linha = l;
                if (a.ProcessoEsperado is { } esperado)
                {
                    var processoEsperado = Planilha.ChaveProcesso(esperado);
                    var atual = porLinha.GetValueOrDefault(l)?.ChaveProcesso;
                    if (!string.Equals(atual, processoEsperado, StringComparison.OrdinalIgnoreCase))
                    {
                        var achadas = lida.Linhas.Where(x => string.Equals(x.ChaveProcesso, processoEsperado, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                        if (achadas.Count == 0)
                            throw new ConflitoPlanilhaException($"O processo {esperado} não está mais na planilha (ela mudou fora do app). Recarregue e tente de novo.");
                        if (achadas.Count > 1)
                            throw new ConflitoPlanilhaException($"Há mais de uma linha para o processo {esperado}. Recarregue a planilha e selecione a linha correta.");
                        linha = achadas[0].Linha;
                    }
                }
                if (a.Originais is not null && porLinha.TryGetValue(linha, out var registro))
                    ConferirValores(lida, registro, a, resultado.Count, indiceNovo, virtualNovo);
            }
            else
            {
                linha = lida.LinhaCabecalho + 1;
                while (ocupadas.Contains(linha)) linha++;
                ocupadas.Add(linha);
                ultimaInserida = Math.Max(ultimaInserida, linha);
            }
            if (linha >= lida.InicioTotais)
                throw new ConflitoPlanilhaException("A tabela tem uma linha de totais. Insira uma linha em branco acima dos totais no Excel e recarregue a planilha.");
            if (linha >= lida.InicioProximaTabela)
                throw new ConflitoPlanilhaException($"Outra tabela começa na linha {lida.InicioProximaTabela}. Libere espaço acima dela no Excel para gravar o processo.");

            // O formulário só conhece os processos da última leitura. A fila ou o Excel podem ter incluído o mesmo número.
            if (cabecalhosOriginais is not null && !a.Excluir && colunaProcesso is not null && a.Valores.TryGetValue(colunaProcesso.Indice, out var valor))
            {
                var exibido = Planilha.ProcessoNormal(valor.Texto ?? valor.Numero?.ToString(CultureInfo.InvariantCulture) ?? "");
                var numero = Planilha.ChaveProcesso(exibido);
                var anterior = a.Linha is null ? null : porLinha.GetValueOrDefault(linha)?.ChaveProcesso;
                if (numero.Length == 0) throw new ConflitoPlanilhaException("Informe o número do processo antes de gravar.");
                if (!string.Equals(numero, anterior, StringComparison.OrdinalIgnoreCase))
                {
                    protocolos ??= lida.Linhas.Select(x => x.ChaveProcesso).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (!protocolos.Add(numero)) throw new ConflitoPlanilhaException($"O processo {exibido} já está na planilha. Confira os dados e tente de novo.");
                }
            }

            var row = Linha(dados, linha, Linha(dados, modelo, null));
            if (a.Excluir)
            {
                // As fórmulas ficam (a linha volta a ser "livre", só com fórmula): apagar a mestra de uma fórmula compartilhada estragaria a coluna.
                foreach (var c in colunas)
                    if (Celula(row, linha, c)?.Element(S + "f") is null) Escrever(p, row, linha, c, ValorNovo.Vazio, null);
                ocupadas.Remove(linha);
            }
            else
            {
                foreach (var (c, v) in a.Valores)
                {
                    // O XML já contém as edições anteriores deste lote e eventuais fórmulas ainda sem valor calculado.
                    var atual = Celula(row, linha, c);
                    if (a.SomenteSeVazias && atual is not null && !p.Valor(atual).EhVazia) continue;
                    var endereco = Planilha.Letra(c) + linha.ToString(CultureInfo.InvariantCulture);
                    if (lida.Protegida && !lida.Desbloqueadas.Contains((linha, c)))
                        throw new ConflitoPlanilhaException($"A célula {endereco} está bloqueada na aba protegida. Confira a proteção no Excel.");
                    if (atual?.Element(S + "f") is not null && a.SubstituirFormulas?.Contains(c) != true)
                        throw new ConflitoPlanilhaException($"A célula {endereco} contém uma fórmula. Recarregue a planilha e confira o campo no Excel.");
                    var regra = lida.Colunas.FirstOrDefault(col => col.Indice == c)?.ValidacaoEm(linha, a.Linha is null ? fimTabela : 0);
                    if (regra is { Data: false } && !v.EhVazio)
                    {
                        var texto = v.Texto ?? v.Numero?.ToString(CultureInfo.InvariantCulture);
                        if (!regra.Opcoes.Contains(texto, StringComparer.OrdinalIgnoreCase))
                        {
                            // Um valor antigo fora da lista pode permanecer intacto, mas não pode ser introduzido de novo.
                            if (atual is not null && p.Valor(atual) is { Formula: null } anterior &&
                                (v.Numero is { } n ? n == anterior.Numero : v.Texto is not null && v.Texto == anterior.Texto)) continue;
                            throw new ConflitoPlanilhaException($"O valor informado não está na lista da célula {endereco}. Recarregue a planilha e escolha uma opção válida.");
                        }
                    }
                    DesfazerMestra(dados, atual);
                    Escrever(p, row, linha, c, v, Celula(Linha(dados, modelo, null), modelo, c));
                }
                // Linha reutilizada pode conter a mestra de uma fórmula compartilhada. Só copie as fórmulas ausentes.
                if (a.Linha is null)
                    foreach (var c in colunas.Where(c => !a.Valores.ContainsKey(c)))
                        if (Celula(row, linha, c)?.Element(S + "f") is null && FormulaDe(dados, modelo, c) is { } f)
                        {
                            var cel = Celula(row, linha, c, Celula(Linha(dados, modelo, null), modelo, c));
                            cel.Elements().Remove();
                            cel.Attribute("t")?.Remove();
                            cel.Add(new XElement(S + "f", Deslocar(f, modelo, linha)));
                        }
            }
            resultado.Add(linha);
        }

        // Textos de apoio abaixo da tabela não aumentam seu intervalo ao editar um processo.
        if (fimTabela > 0 && ultimaInserida > fimTabela) EstenderAte(p, parte, doc, lida, fimTabela, ultimaInserida);
        AtualizarDimensao(doc);
        p.Gravar(parte, doc);
        RecalcularAoAbrir(p);
        return resultado;
    }

    static XElement Linha(XElement dados, int r, XElement? modelo)
    {
        var existente = dados.Elements(S + "row").FirstOrDefault(x => (int?)x.Attribute("r") == r);
        if (existente is not null) return existente;
        var nova = new XElement(S + "row", new XAttribute("r", r));
        if (modelo is not null)
            foreach (var at in modelo.Attributes().Where(at => at.Name.LocalName is "s" or "customFormat" or "ht" or "customHeight" or "spans" || at.Name.LocalName == "dyDescent"))
                nova.SetAttributeValue(at.Name, at.Value);
        var depois = dados.Elements(S + "row").FirstOrDefault(x => ((int?)x.Attribute("r") ?? 0) > r);
        if (depois is null) dados.Add(nova); else depois.AddBeforeSelf(nova);
        return nova;
    }

    static XElement? Celula(XElement? row, int r, int c) =>
        row?.Elements(S + "c").FirstOrDefault(x => (string?)x.Attribute("r") == Planilha.Letra(c) + r.ToString(CultureInfo.InvariantCulture));

    static XElement Celula(XElement row, int r, int c, XElement? modelo)
    {
        var refc = Planilha.Letra(c) + r.ToString(CultureInfo.InvariantCulture);
        var existente = row.Elements(S + "c").FirstOrDefault(x => (string?)x.Attribute("r") == refc);
        if (existente is not null) return existente;
        var nova = new XElement(S + "c", new XAttribute("r", refc));
        if (modelo?.Attribute("s") is { } s) nova.SetAttributeValue("s", s.Value);
        var depois = row.Elements(S + "c").FirstOrDefault(x => (string?)x.Attribute("r") is { } rr && Planilha.Referencia(rr).Coluna > c);
        if (depois is null) row.Add(nova); else depois.AddBeforeSelf(nova);
        return nova;
    }

    static void Escrever(PacoteXlsx p, XElement row, int r, int c, ValorNovo v, XElement? modelo)
    {
        var existente = Celula(row, r, c);
        if (v.EhVazio)
        {
            if (existente is null) return;
            existente.Elements().Remove();
            existente.Attribute("t")?.Remove();
            return;
        }
        var cel = existente ?? Celula(row, r, c, modelo);
        cel.Elements().Remove();
        cel.Attribute("t")?.Remove();
        if (v.Data is { } d) cel.Add(new XElement(S + "v", Planilha.SerialDaData(d, p.DeslocamentoData).ToString("R", CultureInfo.InvariantCulture)));
        else if (v.Numero is { } n) cel.Add(new XElement(S + "v", n.ToString("R", CultureInfo.InvariantCulture)));
        else
        {
            cel.SetAttributeValue("t", "inlineStr");
            var t = new XElement(S + "t", v.Texto);
            if (v.Texto!.Trim() != v.Texto) t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            cel.Add(new XElement(S + "is", t));
        }
    }

    /// <summary>A fórmula da célula da linha-modelo (resolvida pela mestra, se for compartilhada); null sem fórmula.</summary>
    static string? FormulaDe(XElement dados, int r, int c)
    {
        var cel = Celula(dados.Elements(S + "row").FirstOrDefault(x => (int?)x.Attribute("r") == r), r, c);
        if (cel?.Element(S + "f") is not { } f) return null;
        if (f.Value.Length > 0 && (string?)f.Attribute("t") != "shared") return f.Value;
        var si = (string?)f.Attribute("si");
        var mestra = dados.Descendants(S + "f").FirstOrDefault(x => (string?)x.Attribute("t") == "shared" && (string?)x.Attribute("si") == si && x.Value.Length > 0);
        if (mestra is null) return null;
        var (colMestra, linhaMestra) = Planilha.Referencia((string)mestra.Parent!.Attribute("r")!);
        return Deslocar(mestra.Value, linhaMestra, r, c - colMestra);
    }

    /// <summary>As referências relativas à linha <paramref name="de"/> passam para a linha <paramref name="para"/> e andam
    /// <paramref name="colunas"/> colunas (as partes com $ ficam). Nomes de função como LOG10( e DEC2BIN( não são referências.</summary>
    internal static string Deslocar(string formula, int de, int para, int colunas = 0)
    {
        // O qualificador inteiro vem antes dos endereços. Em JAN1:JAN2!A1, JAN1 também é nome de aba.
        const string tokens = """
            "(?:[^"]|"")*" | \[[^\]]*\] |
            (?<![\p{L}\d_.]) (?:'(?:[^']|'')*'|[\p{L}\d_.]+) (?:\s*:\s*(?:'(?:[^']|'')*'|[\p{L}\d_.]+))? ! |
            '(?:[^']|'')*' |
            (?<![\p{L}\d_.]) (?:
                (?<linhas>\$?[0-9]+\s*:\s*\$?[0-9]+) |
                (?<colunas>\$?[A-Za-z]{1,3}\s*:\s*\$?[A-Za-z]{1,3}) |
                (?<celula>\$?[A-Za-z]{1,3}\$?[0-9]+)
            ) (?![\p{L}\d_!.]|\s*\()
            """;
        string Traduzir(string endereco)
        {
            var inicio = endereco[0] == '$' ? 1 : 0;
            var i = inicio;
            while (i < endereco.Length && char.IsAsciiLetter(endereco[i])) i++;
            var coluna = i > inicio ? endereco[..i] : "";
            var linha = endereco[coluna.Length..];
            // Nomes como XFE1 ou ID202612140001 não são endereços.
            int n = 0;
            if (linha.Length > 0 && (!int.TryParse(linha.AsSpan(linha[0] == '$' ? 1 : 0), NumberStyles.None, CultureInfo.InvariantCulture, out n)
                || n is < 1 or > 1048576)) return endereco;
            if (coluna.Length > 0)
            {
                var indice = Planilha.Indice(coluna[inicio..]);
                if (indice >= 16384) return endereco;
                if (inicio == 0 && colunas != 0)
                {
                    if (indice + colunas is < 0 or >= 16384) return "#REF!";
                    coluna = Planilha.Letra(indice + colunas);
                }
            }
            if (linha.Length > 0 && linha[0] != '$')
            {
                if (n + para - de is < 1 or > 1048576) return "#REF!";
                linha = (n + para - de).ToString(CultureInfo.InvariantCulture);
            }
            return coluna + linha;
        }
        return Regex.Replace(formula, tokens, m =>
        {
            if (m.Groups["celula"].Success) return Traduzir(m.Value);
            if (!m.Groups["linhas"].Success && !m.Groups["colunas"].Success) return m.Value;
            return Regex.Replace(m.Value, @"\$?[A-Za-z0-9]+", extremo => Traduzir(extremo.Value));
        }, RegexOptions.IgnorePatternWhitespace);
    }

    /// <summary>Antes de a célula mestra de uma fórmula compartilhada receber outro valor, cada célula do grupo passa a ter a própria fórmula
    /// (deslocada a partir da mestra); sem isso, as outras linhas ficariam apontando para uma mestra que não existe e o Excel "repararia" o arquivo.</summary>
    static void DesfazerMestra(XElement dados, XElement? cel)
    {
        if (cel?.Element(S + "f") is not { } f || (string?)f.Attribute("t") != "shared" || f.Value.Length == 0) return;
        var si = (string?)f.Attribute("si");
        var (cm, lm) = Planilha.Referencia((string)cel.Attribute("r")!);
        foreach (var dep in dados.Descendants(S + "f").Where(x => x != f && (string?)x.Attribute("t") == "shared" && (string?)x.Attribute("si") == si && x.Value.Length == 0).ToList())
        {
            var (cd, ld) = Planilha.Referencia((string)dep.Parent!.Attribute("r")!);
            dep.ReplaceWith(new XElement(S + "f", Deslocar(f.Value, lm, ld, cd - cm)));
        }
    }

    /// <summary>A tabela, a formatação condicional e as validações que terminavam na última linha da tabela passam a ir até a nova.</summary>
    static void EstenderAte(PacoteXlsx p, string parte, XDocument doc, PlanilhaLida lida, int fimAntigo, int fimNovo)
    {
        var primeira = lida.Colunas[0].Indice;
        var ultima = lida.Colunas[^1].Indice;
        string Ajustar(string refs, bool validacao = false) => string.Join(' ', refs.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(r =>
        {
            var ab = r.Split(':');
            if (ab.Length > 2) return r;
            var (c1, l1) = Planilha.Referencia(ab[0]);
            var (c2, l2) = Planilha.Referencia(ab[^1]);
            if (l2 != fimAntigo || l1 < lida.LinhaCabecalho || c1 < primeira || c2 > ultima) return r;
            var ate = fimNovo;
            if (validacao)
            {
                var proxima = lida.Colunas.Where(c => c.Indice >= c1 && c.Indice <= c2).SelectMany(c => c.Validacoes)
                    .Where(v => v.Inicio > fimAntigo).Select(v => v.Inicio).DefaultIfEmpty(int.MaxValue).Min();
                ate = Math.Min(ate, proxima - 1);
                if (ate <= fimAntigo) return r;
            }
            return ab[0] + ":" + Regex.Replace(ab[^1], @"\d+$", ate.ToString(CultureInfo.InvariantCulture));
        }));
        foreach (var (tipo, caminho) in p.Relacoes(parte).Values)
        {
            if (!tipo.EndsWith("/table", StringComparison.Ordinal)) continue;
            var t = p.Ler(caminho);
            if (t?.Root is not { } raiz || (string?)raiz.Attribute("ref") is not { } r || !r.Contains(':')) continue;
            // Outra tabela pode terminar na mesma linha.
            var (a, b) = (Planilha.Referencia(r.Split(':')[0]), Planilha.Referencia(r.Split(':')[1]));
            if (a != (primeira, lida.LinhaCabecalho) || b != (ultima, fimAntigo)) continue;
            raiz.SetAttributeValue("ref", Ajustar(r));
            if (raiz.Element(S + "autoFilter") is { } af && (string?)af.Attribute("ref") is { } ar) af.SetAttributeValue("ref", Ajustar(ar));
            p.Gravar(caminho, t);
            break;
        }
        foreach (var cf in doc.Root!.Elements(S + "conditionalFormatting"))
            if ((string?)cf.Attribute("sqref") is { } sq) cf.SetAttributeValue("sqref", Ajustar(sq));
        foreach (var dv in doc.Root!.Element(S + "dataValidations")?.Elements(S + "dataValidation") ?? [])
            if ((string?)dv.Attribute("sqref") is { } sq) dv.SetAttributeValue("sqref", Ajustar(sq, validacao: true));
        foreach (var sq in doc.Descendants(PacoteXlsx.X14 + "dataValidation").Elements(PacoteXlsx.XM + "sqref"))
            sq.Value = Ajustar(sq.Value, validacao: true);
    }

    /// <summary>Garante a coluna <paramref name="titulo"/> à direita da última. Com tabela do Excel, as colunas que têm título logo à direita
    /// dela (digitadas no Excel sem a tabela crescer, e por isso fora da leitura) entram na tabela; se uma delas já é a coluna pedida, nada
    /// é criado. Senão o título vai para a primeira coluna livre de verdade (sem título nem valores), com o estilo do título vizinho. A
    /// tabela (intervalo, filtro e colunas, com nomes únicos), o filtro da aba, a formatação condicional da tabela inteira, a dimensão e a
    /// largura acompanham. Criar a coluna não pode cobrir valores sem título nem outra tabela.</summary>
    static void AdicionarColuna(PacoteXlsx p, string parte, XDocument doc, PlanilhaLida lida, string titulo)
    {
        var cab = lida.LinhaCabecalho;
        var dados = doc.Root!.Element(S + "sheetData")!;
        var row = Linha(dados, cab, null);
        var ultima = IndiceDaNovaColuna(lida) - 1;
        var (tabIni, tabFim, ultimaLinha) = LeitorPlanilha.IntervaloDaTabela(p, parte, cab, lida.Coluna(ChaveColuna.Processo)?.Indice);
        var comTabela = tabIni >= 0;
        global::Pmvni.Acompanhamento.Celula Titulo(int col) => Celula(row, cab, col) is { } x ? p.Valor(x) : global::Pmvni.Acompanhamento.Celula.Vazia;

        var c = ultima + 1;
        var jaExiste = false;
        if (comTabela)
        {
            // Os títulos encostados na tabela: colunas que o usuário acrescentou e que a tabela não abraçou.
            for (; !Titulo(c).EhVazia; c++)
            {
                var v = Titulo(c);
                if (v.Formula is not null || v.Texto.Trim().Length == 0)
                    throw new ConflitoPlanilhaException($"A célula {Planilha.Letra(c)}{cab}, ao lado da tabela, tem um número ou uma fórmula no lugar de um título; "
                        + $"a coluna \"{titulo}\" não pode ser criada depois dela. No Excel, apague essa célula ou troque-a por um título e tente de novo.");
                if (Planilha.MesmoTitulo(v.Texto, titulo)) { jaExiste = true; break; }
            }
            if (!jaExiste && TemValores(dados, cab, c))
                throw new ConflitoPlanilhaException($"A coluna {Planilha.Letra(c)}, ao lado da tabela, tem valores mas não tem título na linha {cab}; "
                    + $"a coluna \"{titulo}\" não pode ser criada por cima deles. No Excel, dê um título a essa coluna (ou apague esses valores) e tente de novo.");
        }
        else
        {
            // Sem tabela, a coluna não precisa encostar na última: pula as que têm valores soltos.
            while (!Titulo(c).EhVazia || TemValores(dados, cab, c)) c++;
        }
        if (c >= 16384)
            throw new ConflitoPlanilhaException($"Não há coluna livre para \"{titulo}\" até XFD, a última coluna do Excel.");
        if (!jaExiste) Escrever(p, row, cab, c, new ValorNovo(Texto: titulo), Celula(row, cab, c - 1));

        var fimDados = comTabela ? ultimaLinha : lida.Linhas.LastOrDefault()?.Linha ?? cab;
        var letraNova = Planilha.Letra(c);
        string Ate(string refs) => refs.Split(':')[0] + ":" + letraNova + Planilha.Referencia(refs.Split(':')[1]).Linha.ToString(CultureInfo.InvariantCulture);
        foreach (var (tipo, caminho) in p.Relacoes(parte).Values)
        {
            if (!tipo.EndsWith("/table", StringComparison.Ordinal)) continue;
            var t = p.Ler(caminho);
            if (t?.Root is not { } raiz || (string?)raiz.Attribute("ref") is not { } r || !r.Contains(':')) continue;
            var (a, b) = (Planilha.Referencia(r.Split(':')[0]), Planilha.Referencia(r.Split(':')[1]));
            if (a.Coluna <= c && b.Coluna > ultima && a.Linha <= fimDados && b.Linha >= cab)
                throw new ConflitoPlanilhaException($"A coluna \"{titulo}\" alcançaria outra tabela ({r}). Libere espaço à direita da tabela de processos no Excel.");
            if (a != (tabIni, cab) || b != (tabFim, ultimaLinha)) continue;
            raiz.SetAttributeValue("ref", Ate(r));
            if (raiz.Element(S + "autoFilter") is { } af && (string?)af.Attribute("ref") is { } ar && ar.Contains(':')) af.SetAttributeValue("ref", Ate(ar));
            if (raiz.Element(S + "tableColumns") is { } tcs)
            {
                var id = tcs.Elements(S + "tableColumn").Select(x => (int?)x.Attribute("id") ?? 0).DefaultIfEmpty(0).Max();
                var nomes = tcs.Elements(S + "tableColumn").Select(x => (string?)x.Attribute("name") ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
                for (var col = b.Coluna + 1; col <= c; col++)
                {
                    // O nome da coluna da tabela é o texto da célula do título, e não pode repetir: o repetido ganha um número, na célula também.
                    var texto = Titulo(col).Texto;
                    if (texto.Trim().Length == 0 || !nomes.Add(NomeDeTabela(texto)))
                    {
                        var raizNome = texto.Trim().Length == 0 ? "Coluna " + Planilha.Letra(col) : texto.Trim();
                        var k = 2;
                        for (texto = raizNome; !nomes.Add(NomeDeTabela(texto)); k++) texto = raizNome + " " + k.ToString(CultureInfo.InvariantCulture);
                        Escrever(p, row, cab, col, new ValorNovo(Texto: texto), Celula(row, cab, col - 1));
                    }
                    tcs.Add(new XElement(S + "tableColumn", new XAttribute("id", ++id), new XAttribute("name", NomeDeTabela(texto))));
                }
                tcs.SetAttributeValue("count", tcs.Elements(S + "tableColumn").Count());
            }
            p.Gravar(caminho, t);
        }

        // O filtro da própria aba (planilha sem tabela) que ia até a última coluna passa a incluir a nova.
        if (doc.Root!.Element(S + "autoFilter") is { } filtro && (string?)filtro.Attribute("ref") is { } fr && fr.Contains(':')
            && Planilha.Referencia(fr.Split(':')[0]).Linha == cab && Planilha.Referencia(fr.Split(':')[1]).Coluna == ultima)
        {
            filtro.SetAttributeValue("ref", Ate(fr));
            AtualizarNomeDoFiltro(p, parte, Planilha.Letra(ultima), letraNova);
        }
        // A formatação condicional que cobria a tabela de ponta a ponta (linhas inteiras coloridas) alcança a coluna nova.
        if (comTabela && tabFim > tabIni)
            foreach (var cf in doc.Root!.Elements(S + "conditionalFormatting"))
                if ((string?)cf.Attribute("sqref") is { } sq)
                    cf.SetAttributeValue("sqref", string.Join(' ', sq.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(parteRef =>
                        parteRef.Split(':') is [var ini, var fim] && Planilha.Referencia(ini).Coluna == tabIni && Planilha.Referencia(fim).Coluna == tabFim
                        && Planilha.Referencia(fim).Linha > 0 ? Ate(parteRef) : parteRef)));

        if (!jaExiste) GarantirLargura(doc, dados, c + 1); // <col> conta a partir de 1
        // "spans" das linhas é só uma dica de desempenho; a que não cobre a coluna nova sai (o Excel recalcula).
        foreach (var rr in dados.Elements(S + "row"))
            if ((string?)rr.Attribute("spans") is { } sp && sp.Split(':') is [_, var fimSpan] && int.TryParse(fimSpan, out var f) && f < c + 1) rr.Attribute("spans")!.Remove();
        if (doc.Root!.Element(S + "dimension") is { } dim && (string?)dim.Attribute("ref") is { } dr && dr.Contains(':'))
        {
            var (c2, l2) = Planilha.Referencia(dr.Split(':')[1]);
            if (c2 < c) dim.SetAttributeValue("ref", dr.Split(':')[0] + ":" + letraNova + l2.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>O nome de uma coluna de tabela a partir do texto do título: a quebra de linha é escrita como o Excel a escreve.</summary>
    static string NomeDeTabela(string texto) => texto.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "_x000a_");

    /// <summary>Há algum valor (texto, número ou fórmula) na coluna, abaixo do cabeçalho?</summary>
    static bool TemValores(XElement dados, int cab, int c) =>
        dados.Elements(S + "row").Elements(S + "c").Any(x => (string?)x.Attribute("r") is { } r && Planilha.Referencia(r) is var (col, linha) && col == c && linha > cab
            && (x.Element(S + "f") is not null || x.Element(S + "v") is { Value.Length: > 0 } || (x.Element(S + "is") is { } rico && PacoteXlsx.TextoRico(rico).Length > 0)));

    /// <summary>A coluna nova (<paramref name="n"/>, contada a partir de 1) aparece com largura de leitura: sem entrada em &lt;cols&gt;, ganha
    /// uma com a largura da vizinha (ou 24); dentro de uma faixa oculta ou estreita (menos de 12), a faixa é partida e só ela muda.</summary>
    static void GarantirLargura(XDocument doc, XElement dados, int n)
    {
        static bool Cobre(XElement x, int k) => (int?)x.Attribute("min") <= k && (int?)x.Attribute("max") >= k;
        static bool Legivel(XElement x) => (string?)x.Attribute("hidden") is not ("1" or "true")
            && double.TryParse((string?)x.Attribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && w >= 12;
        var cols = doc.Root!.Element(S + "cols");
        var atual = cols?.Elements(S + "col").FirstOrDefault(x => Cobre(x, n));
        if (atual is not null && Legivel(atual)) return;
        var vizinha = cols?.Elements(S + "col").FirstOrDefault(x => Cobre(x, n - 1));
        var largura = vizinha is not null && Legivel(vizinha) ? (string)vizinha.Attribute("width")! : "24";
        var col = new XElement(S + "col", new XAttribute("min", n), new XAttribute("max", n), new XAttribute("width", largura), new XAttribute("customWidth", "1"));
        if (cols is null)
        {
            // A ordem do esquema: sheetPr, dimension, sheetViews, sheetFormatPr, cols, sheetData.
            dados.AddBeforeSelf(new XElement(S + "cols", col));
        }
        else if (atual is null)
        {
            var depois = cols.Elements(S + "col").FirstOrDefault(x => ((int?)x.Attribute("min") ?? 0) > n);
            if (depois is null) cols.Add(col); else depois.AddBeforeSelf(col);
        }
        else
        {
            if (atual.Attribute("style") is { } estilo) col.SetAttributeValue("style", estilo.Value);
            var (min, max) = ((int)atual.Attribute("min")!, (int)atual.Attribute("max")!);
            if (min < n) { var antes = new XElement(atual); antes.SetAttributeValue("max", n - 1); atual.AddBeforeSelf(antes); }
            if (max > n) { var resto = new XElement(atual); resto.SetAttributeValue("min", n + 1); atual.AddAfterSelf(resto); }
            atual.ReplaceWith(col);
        }
    }

    /// <summary>O nome oculto que o Excel guarda para o filtro da aba (<c>_xlnm._FilterDatabase</c>) acompanha o intervalo do filtro.</summary>
    static void AtualizarNomeDoFiltro(PacoteXlsx p, string parte, string letraAntiga, string letraNova)
    {
        var indice = p.Abas.ToList().FindIndex(a => a.Caminho == parte);
        if (indice < 0 || p.Ler("xl/workbook.xml") is not { } wb) return;
        var mudou = false;
        foreach (var nome in wb.Root!.Element(S + "definedNames")?.Elements(S + "definedName") ?? [])
        {
            if ((string?)nome.Attribute("name") != "_xlnm._FilterDatabase" || (int?)nome.Attribute("localSheetId") != indice) continue;
            var novo = Regex.Replace(nome.Value, @":\$" + letraAntiga + @"(\$\d+)$", ":$$" + letraNova + "$1");
            if (novo == nome.Value) continue;
            nome.Value = novo;
            mudou = true;
        }
        if (mudou) p.Gravar("xl/workbook.xml", wb);
    }

    static void AtualizarDimensao(XDocument doc)
    {
        if (doc.Root!.Element(S + "dimension") is not { } dim || (string?)dim.Attribute("ref") is not { } r || !r.Contains(':')) return;
        var ultima = doc.Root!.Element(S + "sheetData")!.Elements(S + "row").Select(x => (int?)x.Attribute("r") ?? 0).DefaultIfEmpty(1).Max();
        var (c2, l2) = Planilha.Referencia(r.Split(':')[1]);
        if (ultima > l2) dim.SetAttributeValue("ref", r.Split(':')[0] + ":" + Planilha.Letra(c2) + ultima.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>O Excel refaz as contas ao abrir (fórmulas novas sem valor guardado) e reconstrói a cadeia de cálculo, que é apagada: uma
    /// cadeia que cita células mudadas faria o Excel "reparar" o arquivo.</summary>
    static void RecalcularAoAbrir(PacoteXlsx p)
    {
        var wb = p.Ler("xl/workbook.xml")!;
        var raiz = wb.Root!;
        var calc = raiz.Element(S + "calcPr");
        if (calc is null)
        {
            calc = new XElement(S + "calcPr");
            // A ordem do esquema é sheets, functionGroups, externalReferences, definedNames, calcPr (2026-11-28, auditoria LIB-13: sem
            // definedNames, o calcPr ia logo depois de sheets, antes de functionGroups/externalReferences, e o Excel "reparava" o arquivo).
            var antes = raiz.Element(S + "definedNames") ?? raiz.Element(S + "externalReferences") ?? raiz.Element(S + "functionGroups") ?? raiz.Element(S + "sheets");
            antes!.AddAfterSelf(calc);
        }
        calc.SetAttributeValue("fullCalcOnLoad", "1");
        p.Gravar("xl/workbook.xml", wb);

        if (!p.Existe("xl/calcChain.xml")) return;
        p.Apagar("xl/calcChain.xml");
        var nomeRels = PacoteXlsx.NomeRels("xl/workbook.xml");
        if (p.Ler(nomeRels) is { } rels)
        {
            rels.Root!.Elements(PacoteXlsx.PR + "Relationship").Where(x => ((string?)x.Attribute("Type") ?? "").EndsWith("/calcChain", StringComparison.Ordinal)).Remove();
            p.Gravar(nomeRels, rels);
        }
        if (p.Ler("[Content_Types].xml") is { } ct)
        {
            ct.Root!.Elements().Where(x => ((string?)x.Attribute("PartName") ?? "") == "/xl/calcChain.xml").Remove();
            p.Gravar("[Content_Types].xml", ct);
        }
    }
}
