namespace Pmvni.App;

/// <summary>Os pedidos de abertura aguardam a fila da janela. Página, marcador e zoom pertencem
/// à instância exibida do documento, mesmo se o usuário fechar e reabrir o mesmo PDF.</summary>
internal sealed class NavegacaoLegislacao
{
    long ultimoPedido, ultimaAbertura;
    public long Solicitar() => ++ultimoPedido;
    public bool PedidoAtual(long pedido) => pedido == ultimoPedido;

    public long? Documento { get; private set; }
    public void SoltarDocumento() => Documento = null;
    public void ExibirDocumento() => Documento = ++ultimaAbertura;
    public bool AindaAberto(long? documento) => documento is not null && documento == Documento;
}

/// <summary>Quais comandos da faixa da Legislação (desenho §11.5) ficam habilitados em cada estado do leitor. Sem tipos WinUI:
/// compilado também nos testes.</summary>
public static class ComandosLegislacao
{
    /// <summary>A dica de Copiar e Copiar citação sem seleção.</summary>
    public const string DicaSemSelecao = "Selecione um trecho do texto.";

    /// <summary>Sempre: Gerenciar anexos, Consultar outras leis, Pesquisar em ▾ (com "Em todas as leis") e Lista de leis; Anexar PDFs…
    /// fora do catálogo só leitura. Com uma lei aberta: páginas, os 4 de escala, "Nesta lei" e
    /// Imprimir (a janela o habilita por <see cref="ComandosImpressao"/>, que vale para todos os módulos); as ocorrências se ela tem texto, Marcadores
    /// se ela tem marcadores, Copiar e Copiar citação com texto selecionado. Com a página e o total conhecidos (2026-11-28), Página anterior
    /// fica desligada na primeira e Próxima página na última, como os botões do rodapé.</summary>
    public static IReadOnlySet<string> Habilitados(bool leiAberta, bool temTexto, bool temSelecao, bool temMarcadores, bool somenteLeitura, bool emTodas = false,
        int? pagina = null, int? totalPaginas = null)
    {
        var h = new HashSet<string>(StringComparer.Ordinal)
        {
            ComandosApp.LegislacaoConsultar, ComandosApp.LegislacaoGerenciar,
            ComandosApp.LegislacaoEscopo, ComandosApp.LegislacaoEscopoTodas, ComandosApp.LegislacaoLista,
        };
        if (!somenteLeitura) h.Add(ComandosApp.LegislacaoAnexar);
        if (!leiAberta) return h;
        if (pagina is not { } p || p > 1) h.Add(ComandosApp.LegislacaoPaginaAnterior);
        if (pagina is not { } q || totalPaginas is not { } t || q < t) h.Add(ComandosApp.LegislacaoPaginaProxima);
        h.UnionWith([
            ComandosApp.LegislacaoZoomMenos, ComandosApp.LegislacaoZoomMais, ComandosApp.LegislacaoAjustarLargura, ComandosApp.LegislacaoPaginaInteira,
            ComandosApp.LegislacaoEscopoLei, ComandosApp.ArquivoImprimir,
        ]);
        // "Em todas as leis" a pesquisa lista os resultados: as ocorrências (F3) são só da pesquisa "Nesta lei".
        if (temTexto && !emTodas) h.UnionWith([ComandosApp.LegislacaoOcorrenciaAnterior, ComandosApp.LegislacaoOcorrenciaProxima]);
        if (temMarcadores) h.Add(ComandosApp.LegislacaoMarcadores);
        if (temSelecao) h.UnionWith([ComandosApp.LegislacaoCopiar, ComandosApp.LegislacaoCopiarCitacao]);
        return h;
    }
}
