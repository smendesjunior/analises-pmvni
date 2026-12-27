using System.Text.Json;
using Pmvni.Composicao.Web;
using Pmvni.Correio;
using Pmvni.Correio.Transporte;

namespace Pmvni.App;

/// <summary>Disponível exclusivamente no autoteste, com dados descartáveis, dois endereços
/// reservados e certificado da instância local. Nunca muda a confiança TLS do Windows.</summary>
internal sealed record LaboratorioEmail(string Host, int Imap, int Smtp, string Sha256, string[] Contas,
    string Senha, string Controle)
{
    public static LaboratorioEmail? CarregarSeAutoteste()
    {
        if (!Autoteste.Ativo || Environment.GetEnvironmentVariable("PMVNI_LAB_CORREIO") is not { Length: > 0 } caminho)
            return null;
        string temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) + Path.DirectorySeparatorChar;
        bool Isolado(string? nome) => !string.IsNullOrEmpty(nome) && Path.IsPathFullyQualified(nome) &&
            Path.GetFullPath(nome).StartsWith(temp, StringComparison.OrdinalIgnoreCase);
        var dados = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente);
        if (!Isolado(dados) || !Isolado(caminho) || !File.Exists(Path.Combine(dados!, "marcador-laboratorio")) ||
            new FileInfo(caminho).Length > 8192)
            throw new InvalidOperationException("O ensaio exige uma pasta temporária identificada.");
        var lab = JsonSerializer.Deserialize<LaboratorioEmail>(File.ReadAllBytes(caminho), JsonSerializerOptions.Web);
        if (lab == null || lab.Host != "127.0.0.1" || !Isolado(lab.Controle) ||
            lab.Contas is not ["ana@laboratorio.invalid", "bia@laboratorio.invalid"] ||
            lab.Imap is < 1024 or > 65535 || lab.Smtp is < 1024 or > 65535 || lab.Sha256.Length != 64)
            throw new InvalidOperationException("Use somente o servidor de ensaio local.");
        return lab;
    }

    public ICorreioRemoto Criar(Conta c) => c.Imap.Host == Host && c.Smtp.Host == Host &&
        c.Imap.Porta == Imap && c.Smtp.Porta == Smtp && Contas.Contains(c.Endereco)
        ? CorreioMailKit.CriarLaboratorio(c, Senha, Sha256) : throw new InvalidOperationException("Conta externa ao ensaio.");

    public static Etiqueta[] EquipeDeApoio() => Enumerable.Range(1, 20)
        .Select(i => new Etiqueta("ana", $"pessoa{i:D2}", "Equipe de apoio", "#23754F", TipoEtiqueta.Responsavel))
        .ToArray();

    public bool CatalogoRestaurado(Preferencias opcoes, bool interacoes)
    {
        var esperadas = Contas.SelectMany(endereco => new[] { "equipeA", "equipeB", "urgente" }
            .Select(chave => (endereco.Split('@')[0], chave))).ToHashSet();
        if (interacoes) esperadas.UnionWith(EquipeDeApoio().Select(e => (e.ContaId, e.Chave)));
        return opcoes.Etiquetas.Length == esperadas.Count &&
            esperadas.SetEquals(opcoes.Etiquetas.Select(e => (e.ContaId, e.Chave)));
    }

    public async Task PrepararAsync(CentralCorreio central, CancellationToken ct)
    {
        if (central.Opcoes.Contas.Any(c => !Contas.Contains(c.Endereco)))
            throw new InvalidOperationException("Os dados do ensaio não estão isolados.");
        foreach (var endereco in Contas)
        {
            string id = endereco.Split('@')[0];
            if (central.Ativa(id)) continue;
            var conta = new Conta(id, endereco, new(Host, Imap, endereco), new(Host, Smtp, endereco))
            {
                Nome = id == "ana" ? "Ana Ribeiro" : "Beatriz Martins",
                Identidades = [new(id == "ana" ? "Ana Ribeiro" : "Beatriz Martins", endereco, "Equipe de projetos · Laboratório")],
                Pastas = new() { [FuncaoPasta.Entrada] = "INBOX", [FuncaoPasta.Enviados] = "Sent",
                    [FuncaoPasta.Rascunhos] = "Drafts", [FuncaoPasta.Arquivo] = "Archives",
                    [FuncaoPasta.Modelos] = "Templates", [FuncaoPasta.Spam] = "Junk",
                    [FuncaoPasta.Lixeira] = "Trash" },
                Copia = CopiaEnviados.Editor
            };
            await central.SalvarContaAsync(conta, new(Senha, Senha), ct);
        }
        if (central.Opcoes.Etiquetas.Length == 0)
            await central.AlterarAsync(p => p with { Etiquetas = Contas.SelectMany(endereco =>
            {
                var id = endereco.Split('@')[0];
                return new Etiqueta[] { new(id, "equipeA", "Equipe A", "#1E7A46", TipoEtiqueta.Responsavel),
                    new(id, "equipeB", "Equipe B", "#226CE0", TipoEtiqueta.Responsavel),
                    new(id, "urgente", "Urgente", "#D75638", TipoEtiqueta.Categoria) };
            }).ToArray() }, ct);
    }
}
