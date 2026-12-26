using System.DirectoryServices.Protocols;
using System.Net;
using System.Text;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Agenda;

/// <summary>Consulta limitada e iniciada pelo usuário. Não segue referências a outros diretórios.</summary>
internal static class DiretorioLdap
{
    const int Limite = 100;
    internal sealed record Resultado(PessoaCorreio[] Pessoas, bool Parcial);

    internal static Task<Resultado> BuscarAsync(ProvedorCorreio provedor, string senha, string termo, CancellationToken ct)
    {
        if (provedor.Tipo != TipoProvedor.Ldap) throw new FormatException("Escolha um diretório LDAP.");
        var uri = ProvedoresAgenda.Validar(provedor);
        ProvedoresAgenda.VerificarAcesso(provedor, senha);
        var pedido = Pedido(uri, termo);
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var conexao = new LdapConnection(new LdapDirectoryIdentifier(uri.IdnHost, uri.Port > 0 ? uri.Port : 636),
                new NetworkCredential(provedor.Usuario, senha), AuthType.Basic);
            return Consultar(conexao, provedor, pedido, ct);
        }, ct);
    }

    internal static SearchRequest Pedido(Uri uri, string termo)
    {
        termo = termo.Trim();
        if (termo.Length is < 2 or > 128 || termo.Any(char.IsControl))
            throw new FormatException("Digite entre 2 e 128 caracteres para consultar o diretório.");
        // RFC 4515. Cada octeto UTF-8 é um valor literal, inclusive os metacaracteres de filtro.
        string valor = string.Concat(Encoding.UTF8.GetBytes(termo).Select(b => $"\\{b:x2}"));
        var baseDn = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (baseDn.Any(char.IsControl)) throw new FormatException("Confira a base de pesquisa do diretório.");
        return new SearchRequest(baseDn, $"(&(mail=*)(|(displayName=*{valor}*)(cn=*{valor}*)(mail=*{valor}*)))",
            SearchScope.Subtree, "displayName", "cn", "mail", "telephoneNumber", "o", "company")
        { TimeLimit = TimeSpan.FromSeconds(12), SizeLimit = Limite, Aliases = DereferenceAlias.Never };
    }

    internal static Resultado Consultar(LdapConnection conexao, ProvedorCorreio provedor, SearchRequest pedido, CancellationToken ct)
    {
        conexao.Timeout = TimeSpan.FromSeconds(15);
        conexao.SessionOptions.ProtocolVersion = 3;
        conexao.SessionOptions.SecureSocketLayer = true;
        conexao.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
        conexao.AutoBind = false;
        ct.ThrowIfCancellationRequested();
        conexao.Bind();
        ct.ThrowIfCancellationRequested();
        SearchResponse resposta;
        bool parcial = false;
        try { resposta = (SearchResponse)conexao.SendRequest(pedido); }
        catch (DirectoryOperationException ex) when (ex.Response is SearchResponse
            { ResultCode: ResultCode.SizeLimitExceeded or ResultCode.TimeLimitExceeded } limitada)
        {
            resposta = limitada;
            parcial = true;
        }
        var pessoas = new List<PessoaCorreio>();
        foreach (SearchResultEntry entrada in resposta.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (pessoas.Count >= Limite) { parcial = true; break; }
            IEnumerable<string> Valores(string nome) => entrada.Attributes[nome]?.GetValues(typeof(string))
                .OfType<string>().Where(v => v.Length is > 0 and <= 2048 && !v.Any(char.IsControl)) ?? [];
            string? Um(string nome) => Valores(nome).FirstOrDefault();
            var enderecos = Valores("mail").Select(Intercambio.Email).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
            if (enderecos.Length == 0) continue;
            string id = Conversas.ChaveLocal(provedor.Id, entrada.DistinguishedName);
            pessoas.Add(new(provedor.ContaId, Um("displayName") ?? Um("cn") ?? enderecos[0], string.Join(", ", enderecos),
                Um("telephoneNumber"), Um("company") ?? Um("o"), Origem: provedor.Id + "/" + id));
        }
        return new([.. pessoas], parcial || resposta.References.Count != 0);
    }
}
