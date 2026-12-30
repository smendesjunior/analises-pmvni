using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    readonly record struct PaginaVisitada(Modulo Modulo, bool NovoRelatorio, bool ProjetosAprovados, TipoDespacho? Despacho, string? Categoria);
    readonly List<PaginaVisitada> paginasVisitadas = [];
    PaginaVisitada? paginaDaFaixa;
    int paginaVisitada = -1;
    bool percorrendoPaginas;

    Task IrParaCategoriaAsync(string categoria) =>
        MudarModuloAsync(Modulo.Ajustes, () => PaginaDeAjustes.MostrarCategoria(categoria));

    // A conversão de um DOCX em PDF é transitória, sem modelo para reabrir como Novo despacho.
    PaginaVisitada DestinoAtual() => new(moduloAtual, moduloAtual == Modulo.Relatorios && novoRelatorioAberto,
        moduloAtual == Modulo.Relatorios && projetosImapAbertos,
        moduloAtual == Modulo.Despachos && novo is { SoPdf: false } despacho ? despacho.Tipo : null,
        moduloAtual == Modulo.Ajustes ? PaginaDeAjustes.CategoriaAtual : null);

    void RegistrarPaginaVisitada()
    {
        if (fechada) return;
        var destino = DestinoAtual();
        if (paginaDaFaixa != destino)
        {
            paginaDaFaixa = destino;
            SelecionarAbaInicialDe(destino.Modulo);
        }
        if (percorrendoPaginas) return;
        if (paginaVisitada >= 0 && paginasVisitadas[paginaVisitada] == destino) return;
        paginasVisitadas.RemoveRange(paginaVisitada + 1, paginasVisitadas.Count - paginaVisitada - 1);
        paginasVisitadas.Add(destino);
        paginaVisitada = paginasVisitadas.Count - 1;
        AtualizarSetasNavegacao();
    }

    void SelecionarAbaInicialDe(Modulo modulo)
    {
        if (!fechada && moduloAtual == modulo && Faixa.Definicao?.Modulo == modulo) Faixa.EscolherAbaInicial();
    }

    void AtualizarSetasNavegacao()
    {
        BotaoPesquisaAnterior.IsEnabled = !percorrendoPaginas && paginaVisitada > 0;
        BotaoPesquisaProxima.IsEnabled = !percorrendoPaginas && paginaVisitada + 1 < paginasVisitadas.Count;
        Dicas.Aplicar(BotaoPesquisaAnterior, "Página anterior", "Volta para a página visitada anteriormente.",
            motivo: MotivoNavegacao(BotaoPesquisaAnterior.IsEnabled, "Não há uma página anterior no histórico."));
        Dicas.Aplicar(BotaoPesquisaProxima, "Próxima página", "Avança pelo histórico de páginas.",
            motivo: MotivoNavegacao(BotaoPesquisaProxima.IsEnabled, "Não há uma página seguinte no histórico."));
    }

    string? MotivoNavegacao(bool habilitado, string motivo) =>
        habilitado ? null : percorrendoPaginas ? "Aguarde a navegação terminar." : motivo;

    async Task PercorrerPaginasAsync(int direcao)
    {
        int indice = paginaVisitada + direcao;
        if (percorrendoPaginas || indice < 0 || indice >= paginasVisitadas.Count) return;
        var destino = paginasVisitadas[indice];
        percorrendoPaginas = true;
        AtualizarSetasNavegacao();
        try
        {
            if (destino.Categoria is { } categoria) await IrParaCategoriaAsync(categoria);
            else await MudarModuloAsync(destino.Modulo);
            if (moduloAtual != destino.Modulo) return;
            if (destino.Modulo == Modulo.Relatorios && destino.NovoRelatorio != novoRelatorioAberto)
            {
                if (destino.NovoRelatorio) await NovoRelatorioAsync();
                else FecharPaginaNovoRelatorio();
            }
            if (destino.Modulo == Modulo.Relatorios) MostrarProjetosImap(destino.ProjetosAprovados);
            if (destino.Modulo == Modulo.Despachos && destino.Despacho != novo?.Tipo)
            {
                if (destino.Despacho is { } tipo) await NovoDespachoAsync(tipo);
                else await SairDoNovoDespachoAsync();
            }
            if (DestinoAtual() == destino) paginaVisitada = indice;
        }
        finally
        {
            percorrendoPaginas = false;
            AtualizarSetasNavegacao();
        }
    }
}
