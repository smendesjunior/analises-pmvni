namespace Pmvni.Agentes.Testes;

// Todos os algarismos da base são zero. O segundo dígito verificador
// propositalmente incorreto impede identificar uma pessoa real.
internal static class DocumentoSintetico
{
    internal static readonly string Cpf = string.Join(".",Enumerable.Repeat(new string('0',3),3))+"-01";
    internal static readonly string Digitos = new string('0',10)+"1";
    internal static string Preencher(string texto) => texto.Replace("{cpf-teste}",Cpf,StringComparison.Ordinal);
}
