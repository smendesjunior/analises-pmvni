using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>2026-12-04: ícones dos comandos que o complemento do e-mail publica para a faixa (id "grupo:chave" + rótulo).</summary>
public class GlifosDoCorreioTestes
{
    [Theory]
    [InlineData("arquivo:cmd_newFolder", "Nova pasta")]
    [InlineData("arquivo:cmd_saveAsFile", "Salvar como")]
    [InlineData("arquivo:cmd_print", "Imprimir")]
    [InlineData("arquivo:cmd_open", "Abrir mensagem")]
    [InlineData("arquivo:cmd_import", "Importar")]
    [InlineData("arquivo:offline", "Sincronizar agora")]
    public void o_grupo_arquivo_nao_da_o_icone_de_arquivar(string id, string rotulo) =>
        Assert.NotEqual(Glifos.Arquivar, GlifosDoCorreio.Para(id, rotulo));

    [Fact]
    public void arquivar_continua_com_o_icone_de_arquivar()
    {
        Assert.Equal(Glifos.Arquivar, GlifosDoCorreio.Para("mensagem:hdrArchiveButton", "Arquivar"));
        Assert.Equal(Glifos.Arquivar, GlifosDoCorreio.Para("cmd_archive", "Arquivar"));
    }

    public static TheoryData<string, string, string> Comandos() => new()
    {
        { "mensagem:hdrTrashButton", "Excluir", Glifos.Excluir },
        { "exibir:quickFilter", "Filtro rápido", Glifos.Filtro },
        { "exibir:cmd_fullZoomReduce", "Reduzir", Glifos.Diminuir },
        { "exibir:cmd_fullZoomEnlarge", "Ampliar", Glifos.Aumentar },
        { "exibir:cmd_fullZoomReset", "Tamanho normal", Glifos.Zoom },
        { "exibir:folders", "Pastas", Glifos.Pasta },
        { "exibir:pane", "Painel de leitura", Glifos.PainelLeitura },
        { "exibir:grp", "Agrupar por", Glifos.Agrupar },
        { "exibir:layout", "Exibição", Glifos.Visualizar },
        { "exibir:ord", "Ordenar por", Glifos.Ordenar },
        { "arquivo:imp", "Importar", Glifos.Importar },
        { "arquivo:sinc", "Sincronizar", Glifos.Sincronizar },
        { "calendario:refreshCalendar", "Recarregar", Glifos.Atualizar },
        { "calendario:calendar-task-new", "Nova tarefa", Glifos.Conferir },
        { "calendario:calendar-event-new", "Novo evento", Glifos.Ano },
        { "arquivo:acc", "Contas", Glifos.Conta },
        { "arquivo:addonsButton", "Extensões e temas", Glifos.Extensoes },
        { "arquivo:x", "Salvar", Glifos.Salvar },
        { "arquivo:y", "Imprimir", Glifos.Imprimir },
        { "arquivo:z", "Abrir arquivo", Glifos.Abrir },
        { "pessoas:book", "Contatos", Glifos.Documento },
        { "pessoas:addressBook", "Contatos", Glifos.Pessoas },
        { "mensagem:hdrReplyButton", "Responder", Glifos.Responder },
        { "mensagem:hdrReplyAllButton", "Responder a todos", Glifos.ResponderATodos },
    };

    [Theory]
    [MemberData(nameof(Comandos))]
    public void cada_comando_tem_o_icone_do_que_faz(string id, string rotulo, string glifo) =>
        Assert.Equal(glifo, GlifosDoCorreio.Para(id, rotulo));
}
