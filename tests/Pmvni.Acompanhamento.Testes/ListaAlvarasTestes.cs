using System.IO.Compression;
using System.Security;
using System.Text;
using Pmvni.Acompanhamento;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

/// <summary>Consulta de alvarás (2026-12-02): a lista do cadastro tem uma aba por ano, com o cabeçalho em posições que mudam. Planilha
/// sintética (nada do cadastro real): 1995 com o cabeçalho na linha 7, 2014 com ENDEREÇO e OBS, 2001 sem cabeçalho.</summary>
public class ListaAlvarasTestes
{
    static string Celula(string referencia, string texto) => $"<c r=\"{referencia}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(texto)}</t></is></c>";
    static string Numero(string referencia, double n) => $"<c r=\"{referencia}\"><v>{n.ToString(System.Globalization.CultureInfo.InvariantCulture)}</v></c>";
    static string Linha(int r, params string[] celulas) => $"<row r=\"{r}\">{string.Concat(celulas)}</row>";

    static string CriarPlanilha(params (string Aba, string Linhas)[] abas)
    {
        var arquivo = Path.Combine(Path.GetTempPath(), "alvaras-" + Guid.NewGuid().ToString("N") + ".xlsx");
        using (var zip = ZipFile.Open(arquivo, ZipArchiveMode.Create))
        {
            void Escrever(string nome, string texto) { using var s = new StreamWriter(zip.CreateEntry(nome).Open(), new UTF8Encoding(false)); s.Write(texto); }
            const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            Escrever("[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            Escrever("xl/workbook.xml", $"<?xml version=\"1.0\"?><workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><sheets>"
                + string.Concat(abas.Select((a, i) => $"<sheet name=\"{a.Aba}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            Escrever("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + string.Concat(abas.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"{Rel}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) + "</Relationships>");
            for (var i = 0; i < abas.Length; i++)
                Escrever($"xl/worksheets/sheet{i + 1}.xml", $"<?xml version=\"1.0\"?><worksheet xmlns=\"{Main}\"><sheetData>{abas[i].Linhas}</sheetData></worksheet>");
        }
        return arquivo;
    }

    static string Exemplo() => CriarPlanilha(
        ("1995", Linha(1, Celula("B1", "PREFEITURA MUNICIPAL DE VENDA NOVA")) + Linha(5, Celula("A5", "ALVARÁS EXPEDIDOS - PROJETOS"))
            + Linha(7, Celula("A7", "NOME"), Celula("B7", "PROTOCOLO"), Celula("C7", "TIPO DE PROJETO"), Celula("D7", "m²"))
            + Linha(8, Celula("A8", "ADEMAR  JOÃO"), Celula("B8", "3317/1995"), Celula("C8", "RESIDENCIAL"), Numero("D8", 200.17))
            + Linha(9, Celula("A9", "ZELINO VENTORIM"), Celula("B9", "3479/1995"), Celula("C9", "COMERCIAL"))),
        ("2014", Linha(6, Celula("A6", "NOME"), Celula("B6", "PROTOCOLO"), Celula("C6", "TIPO DE PROJETO"), Celula("D6", "ENDEREÇO"), Celula("E6", "m²"), Celula("F6", "OBS"))
            + Linha(7, Celula("A7", "ADELSO SCHNEIDER"), Celula("B7", "1952/2014"), Celula("C7", "REQUER ALVARÁ DE LICENÇA"), Celula("D7", "RUA GIOVANI BRIOSCHI"), Numero("E7", 130.96), Celula("F7", "2ª via"))
            + Linha(8, Celula("A8", "ADEMIR ALTOÉ"), Celula("B8", "401/2014"), Celula("C8", "REQUER REFORMA"))),
        ("2001", Linha(7, Celula("A7", "MARIA DA SILVA"), Celula("B7", "77/2001"), Celula("C7", "RESIDENCIAL"), Celula("D7", "INDEFERIDO"))),
        ("Resumo", Linha(1, Celula("A1", "NOME"), Celula("B1", "PROTOCOLO"))));

    [Fact]
    public void le_todas_as_abas_de_ano_com_as_colunas_de_cada_uma()
    {
        var arquivo = Exemplo();
        try
        {
            var lista = ListaAlvaras.Ler(arquivo);
            Assert.Equal(5, lista.Count);                                        // a aba "Resumo" não é ano
            Assert.Equal([2014, 2001, 1995], ListaAlvaras.Anos(lista));
            var a = lista.Single(x => x.Protocolo == "3317/1995");
            Assert.Equal(("ADEMAR JOÃO", "RESIDENCIAL", "200,17", ""), (a.Nome, a.Tipo, a.Area, a.Endereco));
            var b = lista.Single(x => x.Protocolo == "1952/2014");
            Assert.Equal(("RUA GIOVANI BRIOSCHI", "130,96", "2ª via"), (b.Endereco, b.Area, b.Obs));
            Assert.Equal("INDEFERIDO", lista.Single(x => x.Ano == 2001).Area);  // sem cabeçalho: a ordem de sempre
            Assert.Equal("1952/2014", lista.First().Protocolo);                  // ano mais recente e maior protocolo primeiro
        }
        finally { File.Delete(arquivo); }
    }

    [Fact]
    public void colunas_opcionais_ausentes_nao_repetem_valores_de_outras_colunas()
    {
        var arquivo = CriarPlanilha(
            ("2097", Linha(1, Celula("A1", "NOME"), Celula("B1", "PROTOCOLO"), Celula("C1", "ENDEREÇO"), Celula("D1", "OBS"))
                + Linha(2, Celula("A2", "EXEMPLO A"), Celula("B2", "12"), Celula("C2", "RUA A"), Celula("D2", "2ª via"))),
            ("2098", Linha(1, Celula("B1", "NOME"), Celula("C1", "PROTOCOLO"), Celula("D1", "TIPO DE PROJETO"))
                + Linha(2, Celula("B2", "EXEMPLO B"), Celula("C2", "13"), Celula("D2", "REFORMA"))));
        try
        {
            var lista = ListaAlvaras.Ler(arquivo);
            var a = lista.Single(x => x.Ano == 2097);
            Assert.Equal(("", "", "RUA A", "2ª via"), (a.Tipo, a.Area, a.Endereco, a.Obs));
            var b = lista.Single(x => x.Ano == 2098);
            Assert.Equal(("13", "REFORMA", ""), (b.Protocolo, b.Tipo, b.Area));
        }
        finally { File.Delete(arquivo); }
    }

    [Fact]
    public void pesquisa_sem_acento_em_qualquer_coluna_e_por_ano()
    {
        var arquivo = Exemplo();
        try
        {
            var lista = ListaAlvaras.Ler(arquivo);
            Assert.Single(ListaAlvaras.Filtrar(lista, "altoe"));
            Assert.Single(ListaAlvaras.Filtrar(lista, "giovani brioschi"));
            Assert.Single(ListaAlvaras.Filtrar(lista, "3317"));
            Assert.Equal(2, ListaAlvaras.Filtrar(lista, "residencial").Count);
            Assert.Single(ListaAlvaras.Filtrar(lista, "residencial", 2001));
            Assert.Equal(5, ListaAlvaras.Filtrar(lista, "  ").Count);
            Assert.Empty(ListaAlvaras.Filtrar(lista, "ademar 2014"));             // todos os termos precisam aparecer
        }
        finally { File.Delete(arquivo); }
    }

    [Fact]
    public void pesquisa_combina_colunas_da_planilha_e_endereco_exibido_do_acervo()
    {
        var arquivo = CriarPlanilha(("2018", Linha(7, Celula("A7", "Exemplo"), Celula("B7", "65/2018"))));
        try
        {
            var lista = ListaAlvaras.Ler(arquivo);
            var consultas = 0;
            string Complemento(Alvara a) { consultas++; return "Rua São João, 44"; }
            Assert.Single(ListaAlvaras.Filtrar(lista, "exemplo 65", 2018, Complemento));
            Assert.Empty(ListaAlvaras.Filtrar(lista, "joao", 2017, Complemento));
            Assert.Equal(0, consultas);
            Assert.Single(ListaAlvaras.Filtrar(lista, "exemplo sao joao 44", 2018, Complemento));
            Assert.Equal(1, consultas);
            Assert.Empty(ListaAlvaras.Filtrar(lista, "exemplo joao 55", 2018, Complemento));
            Assert.Empty(ListaAlvaras.Filtrar(lista, "joao"));
        }
        finally { File.Delete(arquivo); }
    }

    [Fact]
    public void consulta_ordena_e_filtra_pelo_protocolo_exibido_preservando_o_original()
    {
        var arquivo = CriarPlanilha(("2019",
            Linha(7, Celula("A7", "A"), Celula("B7", "33.746/2018"))
            + Linha(8, Celula("A8", "B"), Celula("B8", "900/2018"))
            + Linha(9, Celula("A9", "C"), Celula("B9", "15"))));
        try
        {
            var lista = ListaAlvaras.Ler(arquivo);
            Assert.Equal([2019, 2018], ListaAlvaras.Anos(lista));
            Assert.Equal(["15", "33.746/2018", "900/2018"], lista.Select(a => a.Protocolo));
            var linha = Assert.Single(ListaAlvaras.Filtrar(lista, "33746/2018", 2018));
            Assert.Equal(2019, linha.Ano);
            Assert.Equal(linha, Assert.Single(ListaAlvaras.Filtrar(lista, "33.746/2018")));
            Assert.Empty(ListaAlvaras.Filtrar(lista, "33746", 2019));
            Assert.Single(ListaAlvaras.Filtrar(lista, "15/2019", 2019));
        }
        finally { File.Delete(arquivo); }
    }

    [Fact]
    public void localiza_a_lista_mais_recente_na_pasta_do_cadastro()
    {
        var kit = Path.Combine(Path.GetTempPath(), "kit-" + Guid.NewGuid().ToString("N"));
        var pasta = Path.Combine(kit, ListaAlvaras.PastaNoKit);
        Directory.CreateDirectory(pasta);
        try
        {
            Assert.Null(ListaAlvaras.Localizar(Path.Combine(kit, "nao-existe")));
            var velha = Path.Combine(pasta, "LISTA DE ALVARÁ att.xlsx");
            var nova = Path.Combine(pasta, "LISTA DE ALVARÁ - ATUALIZADO DEZEMBRO 2026.xlsx");
            File.WriteAllText(velha, "");
            File.WriteAllText(nova, "");
            File.WriteAllText(Path.Combine(pasta, "~$LISTA DE ALVARÁ - temporario.xlsx"), "");
            File.SetLastWriteTimeUtc(velha, new DateTime(2026, 8, 31, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(nova, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal(nova, ListaAlvaras.Localizar(kit));
        }
        finally { Directory.Delete(kit, recursive: true); }
    }

    /// <summary>Só neste computador, com a lista real do kit (PMVNI_TESTE_ALVARAS = caminho): conta as linhas e os anos, sem mostrar dados.</summary>
    [Fact]
    public void lista_real_do_kit_quando_indicada()
    {
        if (Environment.GetEnvironmentVariable("PMVNI_TESTE_ALVARAS") is not { Length: > 0 } real || !File.Exists(real)) return;
        var lista = ListaAlvaras.Ler(real);
        var anos = ListaAlvaras.Anos(lista);
        Assert.True(lista.Count > 5000, $"só {lista.Count} alvarás");
        Assert.Equal(1978, anos.Min());
        Assert.Equal(2026, anos.Max());
        Assert.All(lista, a => Assert.False(string.IsNullOrWhiteSpace(a.Nome) && string.IsNullOrWhiteSpace(a.Protocolo)));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "alvaras-contagem.txt"),
            $"{lista.Count} alvarás, {anos.Count} anos; com endereço {lista.Count(a => a.Endereco.Length > 0)}; com área {lista.Count(a => a.Area.Length > 0)}; "
            + "por ano: " + string.Join(" ", anos.Select(a => $"{a}:{lista.Count(x => x.Ano == a)}")));
    }
}
