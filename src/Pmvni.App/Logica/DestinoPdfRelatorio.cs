namespace Pmvni.App;

/// <summary>As três ações usam o mesmo PDF. Só exportar deixa o arquivo e o recibo na pasta escolhida.</summary>
internal sealed record DestinoPdfRelatorio(string Acao, string Recusa, string Cancelamento, string Bloqueio, string Falha, string Notificacao)
{
    public string Pergunta => Acao + " com avisos?";

    public static readonly DestinoPdfRelatorio Arquivo = new(
        "Exportar", "Exportação recusada", "Exportação cancelada.", "Exportação bloqueada",
        "Não foi possível exportar o PDF", "A exportação do PDF não foi concluída");
    public static readonly DestinoPdfRelatorio Impressao = new(
        "Imprimir", "Impressão recusada", "Impressão cancelada.", "Impressão bloqueada",
        "Não foi possível preparar a impressão", "A impressão não pôde ser preparada");
    public static readonly DestinoPdfRelatorio Anexo = new(
        "Anexar", "Anexo recusado", "Anexo cancelado.", "Anexo bloqueado",
        "Não foi possível preparar o anexo", "O relatório não pôde ser anexado ao e-mail");
}
