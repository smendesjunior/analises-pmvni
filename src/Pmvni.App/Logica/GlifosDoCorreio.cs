namespace Pmvni.App;

/// <summary>Ícone de cada comando que o complemento do e-mail publica para a faixa (MainWindow.CorreioFaixa.cs). Sem tipos WinUI:
/// compilado também nos testes.</summary>
public static class GlifosDoCorreio
{
    static string ChaveDoComando(string id) => id[(id.IndexOf(':') + 1)..].ToLowerInvariant();

    // A dica e o nome acessível continuam com a descrição completa do complemento.
    internal static string Rotulo(string id, string nome) => ChaveDoComando(id) switch
    {
        "bookspanecreatebook" => "Novo catálogo",
        "bookspanecreatecontact" => "Novo contato",
        "bookspanecreatelist" => "Nova lista de e-mails",
        "bookspaneimport" => "Importar catálogos",
        _ => nome
    };

    /// <summary>O id vem como "grupo:chave" e o rótulo é o texto do botão. 2026-12-04: só a parte depois do primeiro ":" decide (o grupo
    /// "arquivo:" continha "arquiv" e dava o ícone de Arquivar a todos os comandos da aba Arquivo), e os comandos que caíam no ícone
    /// genérico de documento (excluir, filtro, zoom, pastas, painel de leitura, agrupar, exibição, ordenação, importar, sincronizar,
    /// contas e extensões) ganharam regra por rótulo ou por id.</summary>
    public static string Para(string id, string rotulo)
    {
        var chave = ChaveDoComando(id);
        var nome = rotulo.Trim().ToLowerInvariant();
        bool Chave(params string[] trechos) => trechos.Any(chave.Contains);
        bool Comeca(params string[] inicios) => inicios.Any(i => nome.StartsWith(i, StringComparison.Ordinal));
        bool Nome(params string[] trechos) => trechos.Any(nome.Contains);

        // Os comandos de pessoas e conversa têm IDs próprios. "Contato" também começa com "conta".
        switch (chave)
        {
            case "bookspanecreatebook": return Glifos.Livro;
            case "bookspanecreatecontact":
            case "button-add-buddy": return Glifos.Pessoas;
            case "bookspanecreatelist": return Glifos.Lista;
            case "button-join-chat": return Glifos.Comentario;
            case "searchbutton": return Glifos.Inspecionar;
        }
        if (Chave("replyall") || Comeca("responder a todos")) return Glifos.ResponderATodos;
        if (Comeca("mais") || chave.EndsWith("more", StringComparison.Ordinal)) return Glifos.MaisOpcoes;
        if (Comeca("mover")) return Glifos.AbrirPasta;
        if (Comeca("copiar")) return Glifos.Copiar;
        if (Comeca("categorizar", "etiqueta")) return Glifos.Etiqueta;
        if (Comeca("marcar", "ler mensagens")) return Glifos.Despacho;
        if (Comeca("spam", "lixo eletr")) return Glifos.Alerta;
        if (Comeca("nova mensagem", "escrever")) return Glifos.Editar;
        if (Comeca("excluir", "apagar") || Chave("trash")) return Glifos.Excluir;
        if (Comeca("salvar como")) return Glifos.SalvarComo;
        if (Comeca("salvar")) return Glifos.Salvar;
        if (Comeca("imprimir", "visualizar impress")) return Glifos.Imprimir;
        if (Comeca("abrir")) return Glifos.Abrir;
        if (Comeca("importar") || Chave("import")) return Glifos.Importar;
        if (Comeca("exportar") || Chave("export")) return Glifos.Exportar;
        if (Nome("filtro")) return Glifos.Filtro;
        if (Chave("zoomreduce") || Comeca("reduzir", "diminuir")) return Glifos.Diminuir;
        if (Chave("zoomenlarge") || Comeca("ampliar", "aumentar")) return Glifos.Aumentar;
        if (Chave("zoom") || Nome("zoom")) return Glifos.Zoom;
        if (Nome("painel de leitura", "painel de mensagem", "painel da mensagem") || Chave("messagepane")) return Glifos.PainelLeitura;
        if (Chave("folderpanegetmessages")) return Glifos.Sincronizar;
        if (Chave("folderpanemorebutton")) return Glifos.AbrirPasta;
        if (Nome("painel de pastas") || Chave("folderpane")) return Glifos.Painel;
        if (Nome("pasta") && Comeca("opções")) return Glifos.AbrirPasta;
        if (Nome("pasta")) return Glifos.Pasta;
        if (Comeca("agrupar", "agrupado") || Chave("group")) return Glifos.Agrupar;
        if (Comeca("ordenar", "ordenação", "classificar") || Chave("sort")) return Glifos.Ordenar;
        if (Comeca("exibição", "exibir", "layout", "densidade")) return Glifos.Visualizar;
        if (Comeca("sincroniz") || Chave("sync")) return Glifos.Sincronizar;
        if (Comeca("receber", "atualizar") || Chave("refresh")) return Glifos.Atualizar;
        if (Nome("thunderai")) return Glifos.Ia;
        if (nome == "conta" || Comeca("contas", "conta ") || Nome(" contas", " conta ") ||
            nome.EndsWith(" conta", StringComparison.Ordinal) || Chave("account")) return Glifos.Conta;
        if (Comeca("extens", "complemento") || Nome("extensões") || Chave("addon")) return Glifos.Extensoes;
        if (Chave("reply", "respond")) return Glifos.Responder;
        if (Chave("forward", "encaminh")) return Glifos.Avancar;
        if (Chave("archiv", "arquiv")) return Glifos.Arquivar;
        if (Chave("delete", "excluir")) return Glifos.Excluir;
        if (Chave("print")) return Glifos.Imprimir;
        if (Chave("save")) return Glifos.Salvar;
        if (Chave("search", "find")) return Glifos.Pesquisar;
        if (Chave("attach")) return Glifos.Anexar;
        if (Chave("contact", "address")) return Glifos.Pessoas;
        // "task" antes de "calendar": os comandos de tarefa do calendário trazem as duas palavras ("refresh" já saiu acima).
        if (Chave("task") || Comeca("tarefa")) return Glifos.Conferir;
        if (Chave("event", "calendar")) return Glifos.Ano;
        if (Chave("setting", "pref")) return Glifos.Engrenagem;
        if (Chave("tag")) return Glifos.Etiqueta;
        if (Chave("filter")) return Glifos.Filtro;
        if (Chave("star", "flag")) return Glifos.Favoritar;
        if (Chave("view")) return Glifos.Visualizar;
        if (Chave("edit")) return Glifos.Editar;
        if (Comeca("nov")) return Glifos.Adicionar;
        return Glifos.Documento;
    }
}
