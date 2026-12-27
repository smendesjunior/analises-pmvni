namespace Pmvni.App;

/// <summary>Uma categoria do menu dos Ajustes: a etiqueta (o nome da página), o título, a frase de ajuda do topo da página, o glifo, se fica
/// no rodapé do menu (como "Sobre e suporte" no WinStatusBar) e, numa subpágina, a etiqueta da categoria-mãe (o item fica dentro dela no menu).</summary>
public sealed record CategoriaAjustes(string Tag, string Titulo, string Ajuda, string Glifo, bool Rodape = false, string? Pai = null);

/// <summary>As categorias dos Ajustes, na ordem do menu (reorganização de 2026-11-23: você → onde ficam as coisas → como cada tela trabalha
/// → IA → kit → sistema; cada opção num lugar só). Sem tipos WinUI: compilado também nos testes.</summary>
public static class CategoriasAjustes
{
    public const string Geral = "geral";
    public const string Profissional = "profissional";
    public const string Pastas = "pastas";
    public const string Relatorios = "relatorios";
    public const string Modulos = "modulos";
    public const string Legislacao = "legislacao";
    public const string Correio = "correio";
    public const string Ia = "ia";
    public const string Modelos = "modelos";
    public const string Kit = "kit";
    public const string Sobre = "sobre";

    public static IReadOnlyList<CategoriaAjustes> Menu { get; } =
    [
        new(Geral, "Geral", "Como o editor abre e a aparência da janela.", Glifos.Engrenagem),
        new(Profissional, "Profissional e assinatura", "Quem assina os despachos e os relatórios e o certificado digital usado no PDF.", Glifos.Conta),
        new(Pastas, "Pastas e fontes de dados", "Onde ficam os processos, a base QGIS, a planilha do Acompanhamento e os logins dos sites da Prefeitura.", Glifos.Pasta),
        new(Relatorios, "Relatórios e revisão", "Zoom, marcas de revisão, painéis, salvamento automático, recuperação e arquivos recentes.", Glifos.Relatorio),
        new(Modulos, "Módulos", "Organize as listas de processos e despachos, configure a geração de PDFs e escolha como preencher o Acompanhamento.", Glifos.Extensoes),
        new(Legislacao, "Legislação", "Escolha onde pesquisar ao abrir uma lei e gerencie os PDFs anexados à biblioteca.", Glifos.Livro),
        new(Correio, "E-mail", "Contas, identidades, avisos e preferências deste computador.", Glifos.Despacho),
        new(Ia, "Inteligência artificial", "As contas das IAs, o que o Novo relatório pergunta antes de seguir e a IA da revisão.", Glifos.Ia),
        new(Modelos, "Modelos da análise", "Escolha o plugin da análise e ajuste o modelo e a inteligência de cada grupo e da auditoria.", Glifos.Propriedades),
        new(Kit, "Kit PMVNI", "Modelos de despacho, plugin de análise e atualizações desta estação.", Glifos.Arquivar),
        new(Sobre, "Sistema", "Atualizações, suporte, transferência de preferências, restauração e informações sobre o Editor.", Glifos.Sobre, Rodape: true),
    ];

    /// <summary>A categoria da etiqueta; uma etiqueta desconhecida leva à primeira (Geral).</summary>
    public static CategoriaAjustes De(string? tag) => Menu.FirstOrDefault(c => c.Tag == tag) ?? Menu[0];
}
