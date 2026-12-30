using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Os grupos do despacho (2026-12-06): a janela flutuante de cada grupo da prévia (<see cref="PaginaNovoDespacho"/>) muda o
/// rascunho por aqui, e cada mudança entra no Desfazer/Refazer do despacho (um retrato do rascunho, <see cref="RascunhoDespacho.Estado"/>).
/// "Adicionar exigência" (faixa › Página Inicial) abre a mesma janela, vazia.</summary>
public sealed partial class MainWindow
{
    readonly Stack<RascunhoDespacho.Estado> desfazerDespacho = new();
    readonly Stack<RascunhoDespacho.Estado> refazerDespacho = new();
    /// <summary>O rascunho a que as pilhas se referem: outro rascunho (tipo, processo, relatório trocados) começa um histórico novo.</summary>
    RascunhoDespacho? rascunhoDoHistorico;
    /// <summary>O último passo do Desfazer veio da digitação na folha: a digitação seguinte no mesmo campo junta-se a ele.</summary>
    bool ultimoPassoFoiDigitacao;

    /// <summary>Uma correção na edição, fora do preparo: só aí cabe uma exigência nova.</summary>
    bool PodeAdicionarExigencia =>
        novo is { Tipo: TipoDespacho.Correcao, Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: not null } && !IaRespondendo;

    void LigarGruposDoDespacho()
    {
        var n = N;
        n.DescreverNaFolha = id => novo?.Rascunho is { } r ? GruposDespacho.Descrever(n.ParagrafosNaFolha, r, id) : null;
        n.GrupoEditado += edicoes => MudarPeloGrupo(r =>
        {
            foreach (var e in edicoes)
                if (e.Rico is { } rico) ConteudoDespacho.AplicarEdicaoRica(r, e.Chave, rico);
                else ConteudoDespacho.AplicarEdicao(r, e.Chave, e.Texto);
        }, digitacao: true, juntar: n.EdicaoContinua);
        n.NovaExigencia += () => { if (PodeAdicionarExigencia) AdicionarExigenciaNaFolha(); };
        n.FraseEditada += (grupo, incluir, edicoes) => MudarPeloGrupo(r =>
        {
            r.IncluirVariavel(grupo, incluir);
            foreach (var e in edicoes)
                if (e.Rico is { } rico) ConteudoDespacho.AplicarEdicaoRica(r, e.Chave, rico);
                else ConteudoDespacho.AplicarEdicao(r, e.Chave, e.Texto);
        });
        n.GrupoVisibilidade += (grupo, visivel) => MudarPeloGrupo(r => r.DefinirGrupoVisivel(grupo, visivel));
        n.CampoCabecalhoVisibilidade += (chave, visivel, campos) =>
            MudarPeloGrupo(r => r.DefinirCampoCabecalhoVisivel(chave, visivel, campos));
        n.CampoRestaurado += chave => MudarPeloGrupo(r => r.RestaurarCampo(chave));
        n.MarcadorExigenciasAlterado += bolinhas => MudarPeloGrupo(r => r.ExigenciasComBolinhas = bolinhas);
        n.ExigenciaMovida += (id, delta) => MudarPeloGrupo(r => r.Mover(id, delta));
        n.ExigenciaExcluida += id => MudarPeloGrupo(r => r.ExcluirExigencia(id));
        n.DescartarRascunhoPedido += () => NaOrigem(DescartarRascunhoNaVezAsync);
        n.DesfazerPedido += () => DesfazerDespacho(desfazer: true);
        n.ExigenciaSeguinte += origem =>
        {
            if (PodeAdicionarExigencia && novo!.Rascunho!.Pendencias.Any(p => p.ItemId == origem && p.Incluida))
                AdicionarExigenciaNaFolha(depoisDe: origem);
        };
        n.RefazerPedido += () => DesfazerDespacho(desfazer: false);
    }

    void AdicionarExigenciaNaFolha(string? grupo = null, string? depoisDe = null)
    {
        string? id = null;
        MudarPeloGrupo(r => id = r.AdicionarExigencia(grupo: grupo ?? (r.Pendencias.LastOrDefault()?.Grupo is { Length: > 0 } g ? g : r.GrupoPadrao), depoisDe: depoisDe));
        if (id is not null) N.AbrirGrupo(GruposDespacho.Exigencia(id), "exigencia:" + id + ":texto");
    }

    /// <summary>Uma mudança vinda da janela do grupo: no rascunho em edição, com Desfazer, e a prévia redesenhada.</summary>
    void MudarPeloGrupo(Action<RascunhoDespacho> mudar, bool digitacao = false, bool juntar = false)
    {
        if (novo is not { Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: { } r }) return;
        MudarRascunho(r, () => mudar(r), digitacao, juntar);
        AtualizarPrevia();
    }

    /// <summary>Guarda o retrato de antes no Desfazer (só se a mudança mudou algo) e esvazia o Refazer.</summary>
    /// <param name="digitacao">A mudança veio da digitação na folha.</param>
    /// <param name="juntar">Continua a digitação anterior no mesmo campo: o Desfazer volta ao retrato de antes da sequência toda,
    /// como num editor de texto, e não letra por letra.</param>
    void MudarRascunho(RascunhoDespacho r, Action mudar, bool digitacao = false, bool juntar = false)
    {
        if (!ReferenceEquals(rascunhoDoHistorico, r)) { desfazerDespacho.Clear(); refazerDespacho.Clear(); rascunhoDoHistorico = r; ultimoPassoFoiDigitacao = false; }
        var antes = r.Salvar();
        mudar();
        if (r.Salvar().Igual(antes))
        {
            // Um espaço no fim do campo é aparado e não muda o rascunho, mas separa as palavras: a letra seguinte abre outro
            // passo do Desfazer, em vez de se juntar a tudo o que foi digitado antes.
            if (digitacao && !juntar) ultimoPassoFoiDigitacao = false;
            return;
        }
        if (!(juntar && ultimoPassoFoiDigitacao && desfazerDespacho.Count > 0)) desfazerDespacho.Push(antes);
        ultimoPassoFoiDigitacao = digitacao;
        refazerDespacho.Clear();
    }

    void DesfazerDespacho(bool desfazer)
    {
        if (novo is not { Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: { } r } || !ReferenceEquals(rascunhoDoHistorico, r)) return;
        var (de, para) = desfazer ? (desfazerDespacho, refazerDespacho) : (refazerDespacho, desfazerDespacho);
        if (!de.TryPop(out var estado)) return;
        para.Push(r.Salvar());
        ultimoPassoFoiDigitacao = false;
        r.Restaurar(estado);
        AtualizarPrevia();
    }

    /// <summary>"Descartar rascunho" (faixa da folha › Despacho, ou o menu do botão direito): depois de confirmar, tudo o que foi editado
    /// sai, inclusive o rascunho guardado em disco, e o despacho é montado de novo só com o que vem do relatório ou do modelo.</summary>
    async Task DescartarRascunhoNaVezAsync()
    {
        if (novo is not { SoPdf: false, Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: not null } s || IaRespondendo) return;
        if (!await ResolverJanelaDoDespachoAsync(s)) return;
        if (!await Perguntas.Atual.ConfirmarAsync("Descartar o rascunho?",
            "Tudo o que foi editado neste despacho será apagado, e ele volta ao que vem do relatório ou do modelo. Esta ação não pode ser desfeita.",
            "Descartar", "Continuar editando", destrutiva: true))
            return;
        if (!ReferenceEquals(novo, s) || s.Passo != PassoNovoDespacho.Conteudo || s.Preparando || s.Gravando) return;
        if (s.Salvamento?.Apagar(RaizRascunhos) == false)
        {
            N.MostrarAviso(InfoBarSeverity.Warning, "Rascunho mantido", "O arquivo mudou ou está inacessível. Confira a lista em Rascunhos.");
            return;
        }
        CancelarResumo();
        s.EsquecerEdicoes();
        N.MostrarRecuperacao(null);
        s.Montar();
        PreencherConteudo(s);
        MostrarPassoAtual(s);
        AtualizarComandos();
        if (s.PedeResumoIa) _ = ResumirComIaAsync(s);
    }

    void AtualizarDesfazerDoDespacho()
    {
        Faixa.Habilitar(ComandosApp.DespachosAdicionarExigencia, PodeAdicionarExigencia);
    }
}
