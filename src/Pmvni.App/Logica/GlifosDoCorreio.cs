namespace Pmvni.App;

/// <summary>Comandos locais com ícone e nome estáveis. A faixa, o menu de overflow e
/// o teclado compartilham os mesmos identificadores.</summary>
internal static class GlifosDoCorreio
{
    internal static readonly AbaFaixa Inicio = new(Faixas.NomePaginaInicial, [
        new(ComandosApp.CorreioResponder, "Responder", Glifos.Responder),
        new("correio.todos", "Responder a todos", Glifos.ResponderATodos),
        new(ComandosApp.CorreioEncaminhar, "Encaminhar", Glifos.Avancar),
        new("correio.etiquetas", "Etiquetas", Glifos.Etiqueta),
        new("correio.lida", "Lida", Glifos.Despacho, TipoComando.Alternar, Descricao: "Marcar como lida ou não lida"),
        new("correio.estrela", "Estrela", Glifos.Favoritar, TipoComando.Alternar),
        new("correio.mover", "Mover", Glifos.Mover),
        new(ComandosApp.CorreioArquivar, "Arquivar", Glifos.Arquivar),
        new(ComandosApp.CorreioExcluir, "Excluir", Glifos.Excluir),
        new("correio.desfazer", "Desfazer", Glifos.Desfazer),
        new("correio.copiar", "Copiar para pasta", Glifos.Copiar),
        new("correio.spam", "Spam", Glifos.Alerta),
        new("correio.restaurar", "Restaurar", Glifos.Restaurar),
        new("correio.anexos", "Salvar no processo", Glifos.Pasta),
    ]);
    internal static readonly AbaFaixa Arquivo = new("Arquivo", [
        new("correio.preparar", "Enviar documentos", Glifos.Anexar, Descricao: "Preparar e-mail com documentos escolhidos"),
        new("correio.abrir", "Abrir EML", Glifos.Abrir),
        new("correio.salvar", "Salvar como EML", Glifos.SalvarComo),
        new("correio.imprimir", "Imprimir", Glifos.Imprimir),
        new("correio.exportar", "Exportar histórico", Glifos.Exportar, Descricao: "Exportar todo o histórico em PDF"),
        new("correio.novapasta", "Nova pasta", Glifos.Pasta),
        new("correio.adicionarConta", "Adicionar conta", Glifos.Adicionar),
        new("correio.contas", "Contas", Glifos.Conta),
        new("correio.regras", "Regras", Glifos.Filtro),
        new("correio.pendencias", "Pendências", Glifos.Pendente),
        new("correio.migracao", "Migração", Glifos.Importar),
    ]);
    internal static readonly AbaFaixa Exibir = new("Exibir", [
        new("correio.filtros", "Filtros", Glifos.Filtro),
        new("correio.pesquisaAvancada", "Busca avançada", Glifos.Inspecionar),
        new("correio.pastas", "Pastas", Glifos.Painel, TipoComando.Alternar),
        new("correio.ampla", "Leitura ampla", Glifos.PainelLeitura, TipoComando.Alternar),
        new("correio.compacta", "Compacta", Glifos.Lista, TipoComando.Alternar),
        new("correio.unificada", "Unificada", Glifos.Agrupar, TipoComando.Alternar),
        new("correio.recentes", "Recentes primeiro", Glifos.Ordenar, TipoComando.Alternar, Descricao: "Mais recentes no início da conversa"),
        new("correio.vistas", "Pesquisas salvas", Glifos.Favorito),
        new("correio.rapidas", "Ações rápidas", Glifos.Executar),
        new("correio.menos", "Reduzir", Glifos.Diminuir),
        new("correio.normal", "Tamanho normal", Glifos.Zoom),
        new("correio.mais", "Ampliar", Glifos.Aumentar),
    ]);
    // O catálogo só descreve comandos. Seleção, rótulos e disponibilidade pertencem à janela.
    static readonly DefinicaoFaixa Mensagens = Faixas.ParaCorreioContextual([Inicio, Arquivo, Exibir]);
    static readonly DefinicaoFaixa Auxiliares = Faixas.ParaCorreioContextual([new(Faixas.NomePaginaInicial, [
        new(ComandosApp.CorreioEmail, "Voltar ao e-mail", Glifos.Voltar)
    ])], "settings");

    static readonly DefinicaoFaixa PrimeiroAcesso = Faixas.ParaCorreioContextual([new(Faixas.NomePaginaInicial, [
        new("correio.abrir", "Abrir e-mail", Glifos.Abrir),
        new("correio.migracao", "Importar perfil", Glifos.Importar),
        new("correio.contas", "Ajustes do e-mail", Glifos.Engrenagem)
    ])], "settings") with { Primario = new("correio.adicionarConta", "Adicionar conta", Glifos.Adicionar) };

    internal static DefinicaoFaixa Faixa(string categoria) =>
        categoria == "inicio" ? PrimeiroAcesso :
        categoria is "addressbook" or "calendar" or "tasks" or "chat" or "settings" ? Auxiliares : Mensagens;
}
