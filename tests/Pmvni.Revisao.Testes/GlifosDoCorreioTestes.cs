using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class GlifosDoCorreioTestes
{
    [Fact]
    public void o_grupo_arquivo_nao_da_o_icone_de_arquivar()
    {
        var f = GlifosDoCorreio.Faixa("");
        Assert.All(f.Abas.Single(a => a.Nome == "Arquivo").Comandos, c => Assert.NotEqual(Glifos.Arquivar, c.Glifo));
        var comandos = Faixas.Comandos(f).Where(c => c.Id.StartsWith("correio.")).ToArray();
        Assert.Equal(comandos.Length, comandos.Select(c => c.Id).Distinct().Count());
        Assert.All(comandos, c => { Assert.NotEmpty(c.Glifo); Assert.NotEmpty(c.Rotulo); });
        Assert.Equal(ComandosApp.CorreioArquivar, comandos.Single(c => c.Glifo == Glifos.Arquivar).Id);
    }

    public static TheoryData<string, string, string> Comandos() => new()
    {
        { ComandosApp.CorreioNovo, "Novo e-mail", Glifos.Adicionar },
        { ComandosApp.CorreioExcluir, "Excluir", Glifos.Excluir },
        { ComandosApp.CorreioArquivar, "Arquivar", Glifos.Arquivar },
        { ComandosApp.CorreioAtualizar, "Atualizar", Glifos.Atualizar },
        { ComandosApp.CorreioResponder, "Responder", Glifos.Responder },
        { "correio.todos", "Responder a todos", Glifos.ResponderATodos },
        { ComandosApp.CorreioEncaminhar, "Encaminhar", Glifos.Avancar },
        { "correio.filtros", "Filtros", Glifos.Filtro },
        { "correio.menos", "Reduzir", Glifos.Diminuir },
        { "correio.mais", "Ampliar", Glifos.Aumentar },
        { "correio.normal", "Tamanho normal", Glifos.Zoom },
        { "correio.pastas", "Pastas", Glifos.Painel },
        { "correio.pesquisaAvancada", "Busca avançada", Glifos.Inspecionar },
        { ComandosApp.CorreioPessoas, "Pessoas", Glifos.Pessoas },
        { ComandosApp.CorreioCalendario, "Agenda", Glifos.Ano },
        { ComandosApp.CorreioTarefas, "Tarefas", Glifos.Conferir },
        { ComandosApp.CorreioConversa, "Conversa", Glifos.Comentario },
        { ComandosApp.CorreioAjustes, "Ajustes", Glifos.Engrenagem },
        { "correio.contas", "Contas", Glifos.Conta },
        { "correio.ampla", "Leitura ampla", Glifos.PainelLeitura },
        { "correio.unificada", "Unificada", Glifos.Agrupar },
        { "correio.recentes", "Recentes primeiro", Glifos.Ordenar },
        { "correio.migracao", "Migração", Glifos.Importar },
        { "correio.salvar", "Salvar como EML", Glifos.SalvarComo },
        { "correio.imprimir", "Imprimir", Glifos.Imprimir },
        { "correio.abrir", "Abrir EML", Glifos.Abrir },
        { "correio.novapasta", "Nova pasta", Glifos.Pasta },
        { "correio.exportar", "Exportar histórico", Glifos.Exportar },
        { "correio.anexos", "Salvar no processo", Glifos.Pasta },
        { "correio.etiquetas", "Etiquetas", Glifos.Etiqueta },
        { "correio.mover", "Mover", Glifos.Mover },
        { "correio.copiar", "Copiar para pasta", Glifos.Copiar },
        { "correio.restaurar", "Restaurar", Glifos.Restaurar },
        { "correio.desfazer", "Desfazer", Glifos.Desfazer },
        { "correio.lida", "Lida", Glifos.Despacho },
        { "correio.estrela", "Estrela", Glifos.Favoritar },
        { "correio.spam", "Spam", Glifos.Alerta },
        { "correio.preparar", "Enviar documentos", Glifos.Anexar }
    };

    [Theory, MemberData(nameof(Comandos))]
    public void cada_comando_tem_o_icone_do_que_faz(string id, string rotulo, string glifo)
    {
        var c = Faixas.Comandos(GlifosDoCorreio.Faixa("")).Single(c => c.Id == id);
        Assert.Equal(rotulo, c.Rotulo);
        Assert.Equal(glifo, c.Glifo);
    }
}
