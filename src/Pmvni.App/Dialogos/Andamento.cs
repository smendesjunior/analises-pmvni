namespace Pmvni.App;

/// <summary>Texto das operações bloqueantes. Não simula etapas ou porcentagens que o motor não informa.</summary>
internal sealed record OperacaoEditor(string Titulo, string Detalhe, bool Cancelavel = false)
{
    internal static readonly OperacaoEditor Ler = new("Abrindo o despacho", "Lendo os dados do processo e do relatório.");
    internal static readonly OperacaoEditor Emitir = new("Gerando o despacho", "Preparando os arquivos Word e PDF para conferência.", true);
    internal static readonly OperacaoEditor Assinar = new("Gerando e assinando", "Preparando o despacho em Word e PDF com assinatura digital.", true);
    internal static readonly OperacaoEditor Gravar = new("Gravando o despacho", "Salvando os arquivos na pasta do processo.");
    internal static readonly OperacaoEditor Converter = new("Gerando o PDF", "Convertendo o despacho em PDF para conferência.", true);
    internal static readonly OperacaoEditor Importar = new("Importando a análise", "Lendo o arquivo dados.json para montar o relatório.");
    internal static readonly OperacaoEditor Abrir = new("Abrindo o relatório", "Carregando o conteúdo e o histórico de revisões.");
    internal static readonly OperacaoEditor Compor = new("Compondo as folhas", "Ajustando os textos e as figuras nas páginas do relatório.");
    internal static readonly OperacaoEditor Imprimir = new("Preparando a impressão", "Montando a prévia das páginas do relatório.");
    internal static readonly OperacaoEditor Exportar = new("Exportando o PDF", "Gerando as páginas do relatório para o arquivo final.");
}
