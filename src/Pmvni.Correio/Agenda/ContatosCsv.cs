using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Agenda;

internal static class ContatosCsv
{
    internal static async Task<PessoaCorreio[]> LerAsync(Stream entrada, string conta, CancellationToken ct)
    {
        using var memoria = new MemoryStream();
        var bloco = new byte[32768];
        int n;
        while ((n = await entrada.ReadAsync(bloco, ct).ConfigureAwait(false)) > 0)
        {
            if (memoria.Length + n > Intercambio.Limite) throw new InvalidDataException("O arquivo excede o limite de 8 MiB.");
            memoria.Write(bloco, 0, n);
        }
        memoria.Position = 0;
        string dados;
        try
        {
            using var leitor = new StreamReader(memoria, new UTF8Encoding(false, true), true, leaveOpen: true);
            dados = await leitor.ReadToEndAsync(ct).ConfigureAwait(false);
        }
        catch (DecoderFallbackException)
        {
            dados = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(memoria.GetBuffer(), 0, (int)memoria.Length);
        }

        using var linhas = new StringReader(dados);
        string primeira = linhas.ReadLine() ?? throw new InvalidDataException("O arquivo está vazio.");
        char delimitador = new[] { ',', ';', '\t' }.MaxBy(d => primeira.Count(c => c == d));
        if (primeira.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && primeira.Length == 5 &&
            primeira[^1] is ',' or ';' or '\t')
        {
            delimitador = primeira[^1];
            dados = linhas.ReadToEnd();
        }
        using var csv = new TextFieldParser(new StringReader(dados))
        {
            TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = true
        };
        csv.SetDelimiters(delimitador.ToString());
        try
        {
            var cabecalho = csv.ReadFields()?.Select(Normalizar).ToArray() ?? throw new InvalidDataException("Falta o cabeçalho das colunas.");
            if (cabecalho.Length > 512) throw new InvalidDataException("Confira o delimitador e as colunas do arquivo.");
            int[] Colunas(params string[] chaves) =>
                [.. chaves.SelectMany(k => Enumerable.Range(0, cabecalho.Length).Where(i => cabecalho[i] == k)).Distinct()];
            var nome = Colunas("displayname", "nomedeexibicao", "nomeparaexibicao", "nomecompleto", "name", "fullname", "exibircomo");
            var primeiro = Colunas("firstname", "primeironome", "nome", "givenname");
            var ultimo = Colunas("lastname", "sobrenome", "apelido", "familyname");
            var emails = Colunas("email", "emails", "emailaddress", "primaryemail", "secondaryemail", "secondemail",
                "enderecoemail", "enderecodeemail", "emailprincipal", "emailsecundario", "email1value", "email2value",
                "email3value", "email2address", "email3address", "enderecodeemail2", "enderecodeemail3");
            var empresa = Colunas("organizacao", "empresa", "company", "organization", "organization1name", "companyname");
            var telefone = Colunas("telefone", "celular", "telefonecelular", "telefonecomercial", "mobilephone",
                "cellularnumber", "workphone", "homephone", "phone", "phone1value");
            var grupo = Colunas("grupo", "group", "lista", "list");
            if (nome.Length + primeiro.Length + ultimo.Length + emails.Length == 0)
                throw new InvalidDataException("Use cabeçalhos como Nome, Sobrenome, E-mail, Telefone e Empresa.");
            var resultado = new List<PessoaCorreio>();
            while (!csv.EndOfData)
            {
                ct.ThrowIfCancellationRequested();
                long numero = csv.LineNumber;
                var campos = csv.ReadFields();
                if (campos == null) break;
                if (campos.Length > cabecalho.Length) throw new InvalidDataException($"A linha {numero} contém colunas extras.");
                IEnumerable<string> Obter(int[] indices) => indices.Where(i => i < campos.Length)
                    .Select(i => campos[i].Trim()).Where(s => s.Length > 0);
                string? Um(int[] indices) => Obter(indices).FirstOrDefault();
                var lista = string.Join(", ", Obter(emails));
                var titulo = Um(nome) ?? string.Join(" ", new[] { Um(primeiro), Um(ultimo) }.OfType<string>());
                if (titulo.Length == 0) titulo = lista;
                if (titulo.Length == 0 && campos.All(string.IsNullOrWhiteSpace)) continue;
                var id = "arquivo/csv/" + Conversas.ChaveLocal(titulo, lista + "\n" + Um(telefone));
                var pessoa = new PessoaCorreio(conta, titulo, lista, Um(telefone), Um(empresa), Origem: id)
                {
                    Grupo = Um(grupo)?.ToLowerInvariant() is "sim" or "yes" or "true" or "1"
                };
                try { resultado.Add(CatalogoAgenda.Validar(pessoa)); }
                catch (FormatException ex) { throw new InvalidDataException($"Confira a linha {numero}. {ex.Message}", ex); }
                if (resultado.Count > 20000) throw new InvalidDataException("Divida o CSV em arquivos de até 20 mil contatos.");
            }
            if (resultado.Count == 0) throw new InvalidDataException("Nenhum contato foi encontrado.");
            return [.. resultado];
        }
        catch (MalformedLineException ex)
        {
            throw new InvalidDataException($"Confira as aspas e as colunas da linha {ex.LineNumber}.", ex);
        }
    }

    static string Normalizar(string nome) => string.Concat(nome.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)))
        .ToLowerInvariant();
}
