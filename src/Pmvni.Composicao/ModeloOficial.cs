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
    /// (só os textos de orientação "_leia" e "_como" mudaram). 2026-12-07 (6.1.0): o modelo do Editor não tem mais o DIAGRAMA DOS
    /// ÍNDICES (html, css e dados_modelo.json sem o bloco "diagrama"); o brasão e as imagens de exemplo continuam os do kit.</summary>
    public static IReadOnlyDictionary<string, string> HashesDoRegistro { get; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["modelo_relatorio.html"] = "83657f7d9294e408a1d946a1c8a83657d72a4646141a324180f90a8e659cc7af",
            ["relatorio.css"] = "7bb079e35dcdfdb7e638ef1a9e1d87441712b39f56d9a4e0067c9f740904916d",
            ["brasao.png"] = "93f35890bd35ddd405ee407f05e5cea059301c7e62634415f19d5c4d9b4092cd",
            ["dados_modelo.json"] = "52a4a3b90e4de3693367782640cf58ef2ad4878979b29cc4b0c43a7f49a8945c",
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
