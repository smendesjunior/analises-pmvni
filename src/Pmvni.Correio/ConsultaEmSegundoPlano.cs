namespace Pmvni.Correio;

/// <summary>Fila de leitura para buscas e conferências. A sessão da conta é a dona da conexão.</summary>
internal static class ConsultaEmSegundoPlano
{
    internal static ICorreioRemoto Para(ICorreioRemoto sessao) =>
        sessao is Transporte.CorreioMailKit imap ? imap.Consultas : sessao;
}
