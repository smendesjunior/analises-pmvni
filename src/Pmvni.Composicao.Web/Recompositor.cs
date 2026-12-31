using Pmvni.Composicao.Kit;
using Pmvni.Revisao;

namespace Pmvni.Composicao.Web;

/// <summary>O que um <see cref="Projeto"/> vira para a tela e para a exportação. <see cref="Dados"/>: o dados.json efetivo (sha256 do
/// recibo); <see cref="Render"/>: em rascunho (a tela abre com campos [ ] em aberto), com os refs dos cards trocados pelos ids
/// estáveis dos itens; <see cref="ErrosFinais"/>: a conferência do kit sem rascunho mais a da revisão (vazia = pode exportar);
/// <see cref="AvisosExportacao"/>: o que só avisa ao exportar (desde a Tarefa 16, "Figura N" literal que mudou de número; as citações a
/// item ou figura excluídos agora estão nos <see cref="ErrosFinais"/> e bloqueiam).</summary>
public sealed record Preparado(byte[] Dados, string CaminhoDados, ResultadoRender Render, ConfigFolhas Config,
    IReadOnlyList<string> ErrosFinais, IReadOnlyList<string> AvisosExportacao);

/// <summary>A edição produziu um relatório que a conferência do kit não aceita nem em rascunho (<see cref="Erros"/>): a tela não muda.</summary>
public sealed class RecomposicaoRecusadaException(IReadOnlyList<string> erros)
    : InvalidOperationException("Recomposição recusada pela conferência do kit: " + string.Join(" ", erros))
{
    public IReadOnlyList<string> Erros { get; } = erros;
}

/// <summary>Projeto → relatório: gera o dados.json efetivo, renderiza com o kit (em rascunho, com os ids de sessão dos itens) e
/// compõe as folhas num <see cref="HostOculto"/>. Dono da <see cref="PastaTrabalho"/> do pacote aberto (as imagens do <c>documento</c>).</summary>
public sealed class Recompositor : IDisposable
{
    // As imagens do pacote estão em assets\ da pasta de trabalho: nada fora dela é lido (Pacote.Ler já amarra o documento aos assets).
    static readonly OpcoesRender Rascunho = new(false, true, ImagensSoNaPasta: true, EditarTextos: true);
    static readonly OpcoesRender Final = new(false, false, ImagensSoNaPasta: true, EditarTextos: true);

    readonly bool entregaComAvisos;
    readonly ModeloCarregado modelo;
    readonly Pmvni.Composicao.Web.PastaTrabalho pasta;

    public Recompositor(ConteudoPacote pacote, ModeloCarregado m)
    {
        ArgumentNullException.ThrowIfNull(pacote);
        entregaComAvisos = pacote.Manifesto.Avisos.Count > 0;
        modelo = m ?? throw new ArgumentNullException(nameof(m));
        pasta = Pmvni.Composicao.Web.PastaTrabalho.Criar(pacote);
    }

    /// <summary>Pasta de trabalho do pacote (<c>&lt;dados&gt;\edicao\&lt;guid&gt;</c>).</summary>
    public string PastaTrabalho => pasta.Caminho;

    /// <summary>Gera o dados.json efetivo de <paramref name="p"/> e o renderiza. Se o kit recusa até em rascunho (por exemplo um campo
    /// vazio), lança <see cref="RecomposicaoRecusadaException"/>. Não muda <paramref name="p"/>; não usa o WebView2.</summary>
    /// <summary>O dados.json efetivo que a tela e o PDF usam (com a conta nominal e a marca da edição). A conferência da exportação compara
    /// com ele: as duas pontas têm de gerar do mesmo jeito, ou toda exportação é recusada como "folhas desatualizadas".</summary>
    public static DadosGerados DadosDaTela(Projeto p) => DadosEfetivos.Gerar(p, apresentarContaNominal: true);

    public Preparado Preparar(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var gerado = DadosDaTela(p);
        var caminho = pasta.CaminhoDados;
        var render = entregaComAvisos ? RelatorioRenderer.PreviaParaRevisao(gerado.Json, caminho, Rascunho, modelo)
            : RelatorioRenderer.Renderizar(gerado.Json, caminho, Rascunho, modelo);
        if (render.Erros.Count > 0) throw new RecomposicaoRecusadaException(render.Erros);
        render = DadosEfetivos.RefsDeSessao(render, gerado.IdsDosItens);
        var textos = new Dictionary<string, Pmvni.Composicao.TextoDoModelo>(render.Textos, StringComparer.Ordinal);
        var config = ConfigFolhas.PadraoDeBytes(modelo, gerado.Json, textos);
        render = render with { Textos = textos };

        var erros = new List<string>();
        if (render.SomenteDiagnostico) erros.Add(ResultadoRender.AvisoDiagnostico);
        try
        {
            erros.AddRange(RelatorioRenderer.Renderizar(gerado.Json, caminho, Final, modelo).Erros);
            erros.AddRange(ConferenciaRevisao.Erros(p));
        }
        catch (Exception ex) when (entregaComAvisos && ex is MoldeErro or InvalidOperationException)
        { erros.Add("Confira a estrutura dos campos antes de exportar: " + ex.Message); }
        // A conferência do kit e a da revisão podem repetir uma mensagem: cada uma aparece uma vez.
        var avisos = ReferenciasCruzadas.FigurasRenumeradas(p).ToList();
        var semCampo = p.TextosDoModelo.Count(t => !t.Key.StartsWith("campo/", StringComparison.Ordinal) && !textos.ContainsKey(t.Key));
        if (semCampo > 0)
            avisos.Add($"Há {semCampo} alteração(ões) de texto sem campo correspondente no modelo atual. Elas continuam no pacote e ficam fora do PDF. Consulte Comparar com o original antes de continuar.");
        return new Preparado(gerado.Json, caminho, render, config, erros.Distinct(StringComparer.Ordinal).ToList(), avisos);
    }

    /// <summary>Carrega o render no documento do <paramref name="host"/> (de composição: fixa a mídia de impressão) e compõe as folhas.</summary>
    public async Task<ResultadoComposicao> ComporAsync(Preparado e, HostOculto host)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(host);
        await host.Documento.CarregarAsync(e.Render, e.Config);
        return await host.Documento.ComporDetalhadoAsync();
    }

    /// <summary>A pasta de trabalho continua viva (a cada recomposição e a cada batimento da trava): nunca vira órfã para outra instância.</summary>
    public void TocarPasta() => pasta.Tocar();

    public void Dispose() => pasta.Dispose();
}
