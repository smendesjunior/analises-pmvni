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

    /// <summary>Uma correção na edição, fora do preparo: só aí cabe uma exigência nova.</summary>
    bool PodeAdicionarExigencia =>
        novo is { Tipo: TipoDespacho.Correcao, Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: not null } && !IaRespondendo;

    void LigarGruposDoDespacho()
    {
        var n = N;
        n.DescreverNaFolha = id => novo?.Rascunho is { } r ? GruposDespacho.Descrever(n.ParagrafosNaFolha, r, id) : null;
        n.DescreverGrupo = grupo => novo is { Rascunho: { } r } s ? GruposDespacho.Descrever(s.Previa(comOcultos: true), r, grupo) : null;
        n.GrupoDaExigenciaNova = () => novo?.Rascunho is { } r ? r.Pendencias.LastOrDefault()?.Grupo is { Length: > 0 } g ? g : r.GrupoPadrao : "";
        n.GrupoEditado += edicoes => MudarPeloGrupo(r =>
        {
            foreach (var e in edicoes)
                if (e.Rico is { } rico) ConteudoDespacho.AplicarEdicaoRica(r, e.Chave, rico);
                else ConteudoDespacho.AplicarEdicao(r, e.Chave, e.Texto);
        });
        n.GrupoVisibilidade += (grupo, visivel) => MudarPeloGrupo(r => r.DefinirGrupoVisivel(grupo, visivel));
        n.CampoRestaurado += chave => MudarPeloGrupo(r => r.RestaurarCampo(chave));
        n.GrupoRestaurado += chaves => MudarPeloGrupo(r => { foreach (var c in chaves) r.RestaurarCampo(c); });
        n.ExigenciaMovida += (id, delta) => MudarPeloGrupo(r => r.Mover(id, delta));
        n.ExigenciaCriada += (grupo, texto, fundamento) => MudarPeloGrupo(r =>
        {
            var id = r.AdicionarExigencia(texto.TextoPlano.Trim(), fundamento, grupo.Length > 0 ? grupo : null);
            r.DefinirRico("exigencia:" + id + ":texto", texto);
        });
        n.DesfazerPedido += () => DesfazerDespacho(desfazer: true);
        n.RefazerPedido += () => DesfazerDespacho(desfazer: false);
        manipuladores[ComandosApp.DespachosAdicionarExigencia] = () =>
        {
            if (PodeAdicionarExigencia)
            {
                string? id = null;
                MudarPeloGrupo(r => id = r.AdicionarExigencia(grupo: n.GrupoDaExigenciaNova?.Invoke()));
                if (id is not null) n.AbrirGrupo(GruposDespacho.Exigencia(id), "exigencia:" + id + ":texto");
            }
            return Task.CompletedTask;
        };
    }

    /// <summary>Uma mudança vinda da janela do grupo: no rascunho em edição, com Desfazer, e a prévia redesenhada.</summary>
    void MudarPeloGrupo(Action<RascunhoDespacho> mudar)
    {
        if (novo is not { Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: { } r }) return;
        MudarRascunho(r, () => mudar(r));
        AtualizarPrevia();
    }

    /// <summary>Guarda o retrato de antes no Desfazer (só se a mudança mudou algo) e esvazia o Refazer.</summary>
    void MudarRascunho(RascunhoDespacho r, Action mudar)
    {
        if (!ReferenceEquals(rascunhoDoHistorico, r)) { desfazerDespacho.Clear(); refazerDespacho.Clear(); rascunhoDoHistorico = r; }
        var antes = r.Salvar();
        mudar();
        if (r.Salvar().Igual(antes)) return;
        desfazerDespacho.Push(antes);
        refazerDespacho.Clear();
    }

    void DesfazerDespacho(bool desfazer)
    {
        if (novo is not { Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: { } r } || !ReferenceEquals(rascunhoDoHistorico, r)) return;
        var (de, para) = desfazer ? (desfazerDespacho, refazerDespacho) : (refazerDespacho, desfazerDespacho);
        if (!de.TryPop(out var estado)) return;
        para.Push(r.Salvar());
        r.Restaurar(estado);
        AtualizarPrevia();
    }

    void AtualizarDesfazerDoDespacho()
    {
        var mesmo = novo?.Rascunho is { } r && ReferenceEquals(rascunhoDoHistorico, r);
        N.DefinirDesfazer(mesmo && desfazerDespacho.Count > 0, mesmo && refazerDespacho.Count > 0);
        Faixa.Habilitar(ComandosApp.DespachosAdicionarExigencia, PodeAdicionarExigencia);
    }
}
