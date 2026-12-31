using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;

namespace Pmvni.Revisao;

// A verificação CMS de cada revisão é independente desta conferência do conteúdo
// que o leitor de PDF efetivamente resolve na primeira via e na coassinada.
internal static class IntegridadeCoassinatura
{
    static InvalidDataException Divergencia() => new(
        "A via coassinada difere da primeira via além da inclusão da assinatura. Confira o PDF original e as assinaturas no VALIDAR do ITI.");

    internal static void Conferir(PdfDocument primeira, PdfDocument final)
    {
        var a = primeira.Internals.Catalog;
        var b = final.Internals.Catalog;
        if (primeira.Info.Elements.GetString("/PMVNIProjeto") != final.Info.Elements.GetString("/PMVNIProjeto") ||
            primeira.Info.Elements.GetString("/PMVNIRegistroQR") != final.Info.Elements.GetString("/PMVNIRegistroQR"))
            throw Divergencia();
        // A árvore de páginas inclui os fluxos, fontes, imagens, geometria, camadas e anotações.
        // Acompanhe as referências também quando o número do objeto continua igual.
        var vistos = new HashSet<PdfReference>(ReferenceEqualityComparer.Instance);
        foreach (var chave in new[] { "/Pages", "/Names", "/AF", "/Collection", "/OCProperties", "/Outlines",
                     "/OpenAction", "/AA", "/Perms", "/PageLabels" })
        {
            if (!Iguais(a.Elements[chave], b.Elements[chave], vistos, 0)) throw Divergencia();
        }
        var original = a.Elements.GetDictionary("/AcroForm");
        var atual = b.Elements.GetDictionary("/AcroForm");
        var antes = original?.Elements.GetArray("/Fields");
        var depois = atual?.Elements.GetArray("/Fields");
        if (antes == null || depois == null || depois.Elements.Count != antes.Elements.Count + 1) throw Divergencia();
        foreach (var chave in new[] { "/XFA", "/NeedAppearances", "/CO", "/DA", "/DR", "/Q" })
            if (!Iguais(original!.Elements[chave], atual!.Elements[chave], vistos, 0)) throw Divergencia();
        for (int i = 0; i < antes.Elements.Count; i++)
            if (!Iguais(antes.Elements[i], depois.Elements[i], vistos, 0)) throw Divergencia();
        var assinatura = depois.Elements.GetDictionary(antes.Elements.Count);
        if (assinatura == null || assinatura.Elements.GetName("/FT") != "/Sig" ||
            assinatura.Elements.GetDictionary("/V")?.Elements.GetName("/Type") != "/Sig" ||
            assinatura.Elements.Keys.Any(k => k is "/A" or "/AA" or "/Kids" or "/AF"))
            throw Divergencia();
    }

    internal static bool Iguais(PdfItem? a, PdfItem? b, HashSet<PdfReference> vistos, int profundidade)
    {
        if (a is null || b is null) return a is null && b is null;
        if (profundidade > 128) return false;
        if (a is PdfReference x)
        {
            if (b is not PdfReference y || !x.ObjectID.Equals(y.ObjectID)) return false;
            return !vistos.Add(x) || Iguais(x.Value, y.Value, vistos, profundidade + 1);
        }
        if (a is PdfDictionary d)
        {
            if (b is not PdfDictionary outra || d.Elements.Count != outra.Elements.Count) return false;
            if (d.Stream is { } fluxo)
            {
                if (outra.Stream == null || !fluxo.Value.AsSpan().SequenceEqual(outra.Stream.Value)) return false;
            }
            else if (outra.Stream != null) return false;
            foreach (var chave in d.Elements.Keys)
                if (!outra.Elements.ContainsKey(chave) || !Iguais(d.Elements[chave], outra.Elements[chave], vistos, profundidade + 1))
                    return false;
            return true;
        }
        if (a is PdfArray lista)
        {
            if (b is not PdfArray outra || lista.Elements.Count != outra.Elements.Count) return false;
            for (int i = 0; i < lista.Elements.Count; i++)
                if (!Iguais(lista.Elements[i], outra.Elements[i], vistos, profundidade + 1)) return false;
            return true;
        }
        return a.GetType() == b.GetType() && a.ToString() == b.ToString();
    }
}
