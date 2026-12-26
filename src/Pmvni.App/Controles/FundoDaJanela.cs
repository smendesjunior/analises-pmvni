using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using CompositionBrush = Windows.UI.Composition.CompositionBrush;

namespace Pmvni.App;

// O destino do Windows recebe dois materiais durante a vida da janela. Cada nova ligação
// de um controlador recria recursos de composição. Só o pincel ativo muda ao navegar.
internal sealed partial class FundoDaJanela : SystemBackdrop
{
    sealed partial class Material(FundoDaJanela janela) : ICompositionSupportsSystemBackdrop
    {
        readonly WeakReference<FundoDaJanela> dono = new(janela);
        CompositionBrush? pincel;

        public CompositionBrush SystemBackdrop
        {
            get => pincel!;
            set
            {
                pincel = value;
                // O Windows também atualiza o pincel ao trocar tema, foco ou transparência.
                if (dono.TryGetTarget(out var fundo) && fundo.Atual == this && fundo.destino is { } alvo)
                    alvo.SystemBackdrop = value;
            }
        }
    }

    ICompositionSupportsSystemBackdrop? destino;
    MicaController? mica;
    DesktopAcrylicController? acrilico;
    Material? fundoMica, fundoAcrilico;
    bool usarAcrilico = true;

    Material? Atual => usarAcrilico ? fundoAcrilico : fundoMica;
    internal bool AcrilicoAtivo => usarAcrilico && destino?.SystemBackdrop != null && fundoAcrilico?.SystemBackdrop != null;
    internal bool MicaAtiva => !usarAcrilico && destino?.SystemBackdrop != null && fundoMica?.SystemBackdrop != null;
    internal static bool Disponivel => MicaController.IsSupported() && DesktopAcrylicController.IsSupported();

    internal void Selecionar(bool vidro)
    {
        if (usarAcrilico == vidro) return;
        usarAcrilico = vidro;
        if (destino is { } alvo && Atual?.SystemBackdrop is { } pincel) alvo.SystemBackdrop = pincel;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop alvo, XamlRoot raiz)
    {
        base.OnTargetConnected(alvo, raiz);
        destino = alvo;
        try
        {
            var configuracao = GetDefaultSystemBackdropConfiguration(alvo, raiz);
            mica = new MicaController();
            acrilico = new DesktopAcrylicController();
            mica.SetSystemBackdropConfiguration(configuracao);
            acrilico.SetSystemBackdropConfiguration(configuracao);
            fundoMica = new(this);
            fundoAcrilico = new(this);
            if (!mica.AddSystemBackdropTarget(fundoMica) || !acrilico.AddSystemBackdropTarget(fundoAcrilico))
                throw new NotSupportedException("Os materiais da janela estão indisponíveis.");
        }
        catch
        {
            Liberar();
            throw;
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop alvo)
    {
        try
        {
            Liberar();
            alvo.SystemBackdrop = null!;
        }
        finally { base.OnTargetDisconnected(alvo); }
    }

    void Liberar()
    {
        destino = null;
        fundoMica = fundoAcrilico = null;
        using var a = acrilico;
        using var m = mica;
        acrilico = null;
        mica = null;
        a?.RemoveAllSystemBackdropTargets();
        m?.RemoveAllSystemBackdropTargets();
    }
}
