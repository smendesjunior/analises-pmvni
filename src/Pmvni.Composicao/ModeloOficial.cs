using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;

namespace Pmvni.Composicao;

/// <summary>Modelo oficial de relatório já verificado contra o registro de templates.</summary>
public sealed record ModeloCarregado(
    string Html,
    string Css,
    byte[] Brasao,
    string Revisao,
    IReadOnlyDictionary<string, string> Sha256);

/// <summary>
/// Modelo HTML oficial do relatório (revisão 18), embutido byte a byte no assembly.
/// Os hashes vêm do registro TEMPLATES_OFICIAIS.json do kit de treinamento.
/// </summary>
public static class ModeloOficial
{
    public const string Revisao = "18";

    /// <summary>Arquivos embutidos como EmbeddedResource (nome lógico = nome do arquivo).</summary>
    private static readonly string[] ArquivosEmbutidos =
    {
        "modelo_relatorio.html",
        "relatorio.css",
        "brasao.png",
        "dados_modelo.json",
        "exemplo_figura.png",
        "exemplo_mapa.png",
    };

    /// <summary>Hashes sha256 (minúsculos) de todos os arquivos da revisão 18 (os <c>files</c> do TEMPLATES_OFICIAIS.json). 2026-11-28: a
    /// revisão 18 do kit não tem mais o gerar_relatorio.py (o gerador é o gerar-rpmvni.mjs do plugin), e o dados_modelo.json é o do kit
    /// (só os textos de orientação "_leia" e "_como" mudaram).</summary>
    public static IReadOnlyDictionary<string, string> HashesDoRegistro { get; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["modelo_relatorio.html"] = "ec5afa5e4d51a8d5a953554238fa198e3a08f3cba0e37c0a5d6eb46a989ac0e8",
            ["relatorio.css"] = "602068b76684b960f45fac8cfcfa07fde82ab68839a4d7a8bed785438f59ac22",
            ["brasao.png"] = "93f35890bd35ddd405ee407f05e5cea059301c7e62634415f19d5c4d9b4092cd",
            ["dados_modelo.json"] = "7273aecbe218dddbdd3e954ec44d9a422f364bd3c89ab55e412cda71734495b2",
            ["exemplo_figura.png"] = "cbbf837e4eb816a42b642bf7e139090364ea98d6e9f603edcfc8e42a65a2244e",
            ["exemplo_mapa.png"] = "eb394af4244712323ece453db1296f48617fd3e47a3a815ac27deabbe1e50eea",
        });

    /// <summary>
    /// Lê e verifica os arquivos embutidos. Lança <see cref="InvalidOperationException"/>
    /// se algum arquivo não conferir com o registro da revisão 18.
    /// </summary>
    public static ModeloCarregado Carregar()
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var conteudos = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        foreach (var nome in ArquivosEmbutidos)
        {
            var conteudo = LerArquivo(nome);
            var real = Sha256Hex(conteudo);
            var esperado = HashesDoRegistro[nome];

            if (!string.Equals(real, esperado, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Modelo oficial rev. {Revisao} inconsistente: '{nome}' tem sha256 {real}, " +
                    $"mas o registro exige {esperado}. Recompile com o modelo correto do kit.");
            }

            hashes[nome] = real;
            conteudos[nome] = conteudo;
        }

        return new ModeloCarregado(
            Html: Encoding.UTF8.GetString(conteudos["modelo_relatorio.html"]),
            Css: Encoding.UTF8.GetString(conteudos["relatorio.css"]),
            Brasao: conteudos["brasao.png"],
            Revisao: Revisao,
            Sha256: new ReadOnlyDictionary<string, string>(hashes));
    }

    /// <summary>Devolve os bytes exatos de um arquivo embutido (ex.: dados_modelo.json, exemplo_figura.png).</summary>
    public static byte[] LerArquivo(string nome)
    {
        if (!ArquivosEmbutidos.Contains(nome, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Arquivo '{nome}' não faz parte do modelo oficial rev. {Revisao}.", nameof(nome));
        }

        using var fluxo = typeof(ModeloOficial).Assembly.GetManifestResourceStream(nome)
            ?? throw new InvalidOperationException($"Recurso embutido '{nome}' ausente do assembly.");
        using var memoria = new MemoryStream();
        fluxo.CopyTo(memoria);
        return memoria.ToArray();
    }

    private static string Sha256Hex(byte[] conteudo) =>
        Convert.ToHexString(SHA256.HashData(conteudo)).ToLowerInvariant();
}
