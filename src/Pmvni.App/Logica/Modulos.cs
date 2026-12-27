namespace Pmvni.App;

/// <summary>Módulos principais do app, na ordem do trilho (desenho §9). Ajustes fica embaixo.</summary>
/// Os sistemas da Prefeitura (2026-11-16) vêm depois de Ajustes no enum, para Ctrl+1 … Ctrl+5 e o número de Ajustes não mudarem.
/// Imóveis (consulta à base QGIS, 2026-11-16) e Acompanhamento de processos (2026-11-17) também vêm no fim do enum, sem atalho.
/// Consulta de alvarás (2026-12-02) entra no fim, sem atalho.
/// WhatsApp Web (2026-12-11) entra no fim, sem atalho: navegador próprio (perfil e extensões só dele), fora dos sistemas da Prefeitura.
public enum Modulo { Relatorios, Despachos, Processos, Legislacao, Ajustes, Essencial, Gpi, Alfresco, Imoveis, Acompanhamento, Alvaras, Correio, Cad, WhatsApp, Pdf, Gemini }

/// <summary>Rótulo, ícone e atalho de cada módulo no trilho. Sem tipos WinUI: compilado também nos testes.</summary>
public static class Modulos
{
    public static string Rotulo(Modulo m) => m switch
    {
        Modulo.Relatorios => "Relatórios",
        Modulo.Despachos => "Despachos",
        Modulo.Processos => "Processos",
        Modulo.Legislacao => "Legislação",
        Modulo.Ajustes => "Ajustes",
        Modulo.Essencial => "Essencial",
        Modulo.Gpi => "GPI",
        Modulo.Alfresco => "Alfresco",
        Modulo.Imoveis => "Imóveis",
        Modulo.Cad => "CAD",
        Modulo.Pdf => "PDF",
        Modulo.Acompanhamento => "Acompanhamento",
        Modulo.Correio => "E-mail",
        Modulo.Alvaras => "Alvarás",
        Modulo.WhatsApp => "WhatsApp",
        Modulo.Gemini => "Gemini",
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };

    /// <summary>O glifo Segoe Fluent do módulo: reserva quando o ícone colorido (<see cref="ChaveIcone"/>) não carrega.</summary>
    public static string Glifo(Modulo m) => m switch
    {
        Modulo.Relatorios => Glifos.Relatorio,
        Modulo.Despachos => Glifos.Despacho,
        Modulo.Processos => Glifos.Pasta,
        Modulo.Legislacao => Glifos.Livro,
        Modulo.Ajustes => Glifos.Engrenagem,
        Modulo.Essencial or Modulo.Gpi or Modulo.Alfresco => Glifos.Globo,
        Modulo.Imoveis => Glifos.Mapa,
        Modulo.Pdf => Glifos.Documento,
        Modulo.Cad => Glifos.Cotas,
        Modulo.Acompanhamento => Glifos.Grafico,
        Modulo.Correio => Glifos.Despacho,
        Modulo.Alvaras => Glifos.Certificado,
        Modulo.WhatsApp => Glifos.Comentario,
        Modulo.Gemini => Glifos.Ia,
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };

    /// <summary>A chave do ícone colorido do módulo (DataTemplate em <c>Recursos\IconesModulos.xaml</c>): "PmvniIconeRelatorios" etc.</summary>
    public static string ChaveIcone(Modulo m) => Enum.IsDefined(m) ? "PmvniIcone" + m : throw new ArgumentOutOfRangeException(nameof(m));

    /// <summary>A posição do módulo nos atalhos (Ctrl+1 … Ctrl+5) e nas teclas de acesso (Alt, 1 … 5), na ordem do trilho.</summary>
    public static int Numero(Modulo m) => Enum.IsDefined(m) ? (int)m + 1 : throw new ArgumentOutOfRangeException(nameof(m));

    /// <summary>O id do comando que leva ao módulo (<c>modulo.relatorios</c> …).</summary>
    public static string Comando(Modulo m) => m switch
    {
        Modulo.Relatorios => ComandosApp.ModuloRelatorios,
        Modulo.Despachos => ComandosApp.ModuloDespachos,
        Modulo.Processos => ComandosApp.ModuloProcessos,
        Modulo.Legislacao => ComandosApp.ModuloLegislacao,
        Modulo.Ajustes => ComandosApp.ModuloAjustes,
        Modulo.Essencial => ComandosApp.ModuloEssencial,
        Modulo.Gpi => ComandosApp.ModuloGpi,
        Modulo.Alfresco => ComandosApp.ModuloAlfresco,
        Modulo.Imoveis => ComandosApp.ModuloImoveis,
        Modulo.Pdf => ComandosApp.ModuloPdf,
        Modulo.Cad => ComandosApp.ModuloCad,
        Modulo.Acompanhamento => ComandosApp.ModuloAcompanhamento,
        Modulo.Correio => ComandosApp.ModuloCorreio,
        Modulo.Alvaras => ComandosApp.ModuloAlvaras,
        Modulo.WhatsApp => ComandosApp.ModuloWhatsApp,
        Modulo.Gemini => ComandosApp.ModuloGemini,
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };

    /// <summary>O módulo de um id <c>modulo.*</c>; null para os outros ids.</summary>
    public static Modulo? DoComando(string id) => Enum.GetValues<Modulo>().Select(m => (Modulo?)m).FirstOrDefault(m => Comando(m!.Value) == id);

    /// <summary>A dica do item do trilho: "Relatórios (Ctrl+1)".</summary>
    public static string Dica(Modulo m) => TemAtalho(m) ? $"{Rotulo(m)} (Ctrl+{Numero(m)})" : $"{Rotulo(m)}: {Descricao(m)}";

    /// <summary>Só os cinco primeiros módulos têm Ctrl+1 … Ctrl+5; os sistemas e Imóveis não têm atalho.</summary>
    public static bool TemAtalho(Modulo m) => (int)m <= (int)Modulo.Ajustes;

    /// <summary>Os sistemas da Prefeitura que abrem num navegador dentro do app.</summary>
    public static bool EhSite(Modulo m) => m is Modulo.Essencial or Modulo.Gpi or Modulo.Alfresco;

    /// <summary>O endereço inicial de cada sistema.</summary>
    public static string Endereco(Modulo m) => m switch
    {
        Modulo.Essencial => "https://vendanova.essencialbpms.com.br/login.html#!/minhamesa",
        Modulo.Gpi => "https://gpi12.cloud.el.com.br/ServerExec/acessoBase/",
        Modulo.Alfresco => "http://alfresco.vendanova.es.gov.br:8080/share/page/repository#filter=path%7C%2FSites%2Fpmvni%2FdocumentLibrary%2FObras&page=1",
        Modulo.WhatsApp => "https://web.whatsapp.com/",
        Modulo.Gemini => "https://gemini.google.com/app",
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };

    public static string Descricao(Modulo m) => m switch
    {
        // 2026-12-02: com maiúscula: o texto é o subtítulo do cabeçalho dos sites e da dica do trilho.
        Modulo.Essencial => "Processos e protocolos (Essencial BPMS)",
        Modulo.Gpi => "Gestão pública integrada (GPI)",
        Modulo.Alfresco => "Documentos de Obras no Alfresco",
        Modulo.Imoveis => "Consulta de imóveis na base QGIS",
        Modulo.Pdf => "Análise pontual de projetos em PDF",
        Modulo.Cad => "Desenhos DWG, medições e conferência de projetos",
        Modulo.Acompanhamento => "Acompanhamento de processos (planilha de tramitação)",
        Modulo.Correio => "Caixa de entrada, mensagens e calendário",
        Modulo.Alvaras => "Alvarás expedidos desde 1978 (lista do cadastro municipal)",
        Modulo.WhatsApp => "Conversas do WhatsApp Web, com extensões do Chrome",
        Modulo.Gemini => "Conversas com o Google Gemini dentro do Editor",
        _ => "",
    };

    /// <summary>Ajustes fica no pé do trilho, separado dos módulos de trabalho.</summary>
    public static bool Embaixo(Modulo m) => m == Modulo.Ajustes;
}
